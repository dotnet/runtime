// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Sets up the directory structure for a SuperPMI collection in CI:
//  1. Creates the correlation payload (sent to every Helix machine) with Core_Root and superpmi-driver.
//  2. For PMI collections, clones and builds dotnet/jitutils and adds pmi.dll to the correlation payload.
//  3. For PMI/crossgen2/nativeaot collections, partitions the input assemblies into buckets of about
//     -max_size MB under workitem/collectAssembliesDirectory/<collection>/<N>/binaries, one Helix work item each.
//  4. For benchmarks collections, clones dotnet/performance into the work item directory.
//  5. Sets the pipeline variables used by superpmi-collect.proj.
// It runs on the build agent, which cross-builds arm/arm64 on x64, so it can't be part of the target-arch
// superpmi-driver: ./dotnet.sh src/coreclr/scripts/SuperPmiCollectSetup.cs -- <options>
//
// The Helix queues are defined below rather than in eng/pipelines/coreclr/templates/helix-queues-setup.yml.

#:package System.CommandLine@$(SystemCommandLineVersion)
#:property Configuration=Release
#:property TargetFramework=$(BundledNETCoreAppTargetFramework)
#:property PublishAot=false

using System.CommandLine;
using System.Diagnostics;
using System.Text.RegularExpressions;

var collectionTypeOption = new Option<string>("-collection_type") { Description = "Type of the SPMI collection to be done (nativeaot, crossgen2, pmi, run, run_tiered, run_pgo, run_pgo_optrepeat)", Required = true };
var collectionNameOption = new Option<string>("-collection_name") { Description = "Name of the SPMI collection to be done (e.g., libraries, libraries_tests, coreclr_tests, benchmarks, aspnet2, aspire)", Required = true };
var payloadDirectoryOption = new Option<string>("-payload_directory") { Description = "Path to payload directory to create: subdirectories are created for the correlation payload as well as the per-partition work items", Required = true };
var sourceDirectoryOption = new Option<string>("-source_directory") { Description = "Path to source directory", Required = true };
var coreRootDirectoryOption = new Option<string>("-core_root_directory") { Description = "Path to Core_Root directory", Required = true };
var releaseCoreRootDirectoryOption = new Option<string>("-release_core_root_directory") { Description = "Path to release Core_Root directory", Required = true };
var archOption = new Option<string>("-arch") { Description = "Architecture", Required = true };
var platformOption = new Option<string>("-platform") { Description = "OS platform", Required = true };
var mchFileTagOption = new Option<string?>("-mch_file_tag") { Description = "Tag to be used to mch files" };
var inputDirectoryOption = new Option<string?>("-input_directory") { Description = "Directory containing assemblies which SuperPMI will use for collection (for pmi/crossgen2 collections)" };
var maxSizeOption = new Option<string?>("-max_size") { Description = "Max size of each partition in MB (for pmi/crossgen2 collections)" };
var publicQueuesOption = new Option<bool>("-public_queues") { Description = "Whether to set up for public queues (or internal ones, if not specified)" };
var targetOsOption = new Option<string?>("-target_os") { Description = "Target OS for cross-targeting crossgen2 collections (e.g., 'browser' for wasm). Defaults to the host platform." };
var targetArchOption = new Option<string?>("-target_arch") { Description = "Target architecture for cross-targeting crossgen2 collections (e.g., 'wasm'). Defaults to the host architecture." };
var targetRuntimePackDirectoryOption = new Option<string?>("-target_runtime_pack_directory") { Description = "Path to the target's CoreCLR runtime pack `runtimes/<rid>` directory. Required for cross-targeting crossgen2 collections: its managed assemblies are the crossgen2 reference set and, for the 'libraries' collection, part of the assemblies to collect over." };

var rootCommand = new RootCommand("Sets up the Helix payload and pipeline variables for a SuperPMI collection.")
{
    collectionTypeOption, collectionNameOption, payloadDirectoryOption, sourceDirectoryOption, coreRootDirectoryOption,
    releaseCoreRootDirectoryOption, archOption, platformOption, mchFileTagOption, inputDirectoryOption, maxSizeOption,
    publicQueuesOption, targetOsOption, targetArchOption, targetRuntimePackDirectoryOption
};

rootCommand.SetAction(result =>
{
    try
    {
        Settings settings = Settings.Create(
            result.GetValue(collectionTypeOption)!,
            result.GetValue(collectionNameOption)!,
            result.GetValue(payloadDirectoryOption)!,
            result.GetValue(sourceDirectoryOption)!,
            result.GetValue(coreRootDirectoryOption)!,
            result.GetValue(releaseCoreRootDirectoryOption)!,
            result.GetValue(archOption)!,
            result.GetValue(platformOption)!,
            result.GetValue(mchFileTagOption),
            result.GetValue(inputDirectoryOption),
            result.GetValue(maxSizeOption),
            result.GetValue(publicQueuesOption),
            result.GetValue(targetOsOption),
            result.GetValue(targetArchOption),
            result.GetValue(targetRuntimePackDirectoryOption));
        new CollectSetup(settings).Run();
        return 0;
    }
    catch (ArgumentValidationException e)
    {
        Console.WriteLine(e.Message);
        return 1;
    }
    catch (SetupException e)
    {
        Console.Error.WriteLine("Error: " + e.Message);
        return 1;
    }
});

ParseResult parseResult = rootCommand.Parse(args);
int exitCode = parseResult.Invoke();
return parseResult.Errors.Count > 0 ? 2 : exitCode;

/// <summary>An invalid argument: the message is printed to stdout and the exit code is 1.</summary>
sealed class ArgumentValidationException(string message) : Exception(message);

/// <summary>An expected setup failure: the message is printed to stderr and the exit code is 1.</summary>
sealed class SetupException(string message) : Exception(message);

sealed record Settings(
    string CollectionType,
    string CollectionName,
    string PayloadDirectory,
    string SourceDirectory,
    string CoreRootDirectory,
    string ReleaseCoreRootDirectory,
    string Arch,
    string Platform,
    string? MchFileTag,
    string? InputDirectory,
    long MaxSize,
    bool PublicQueues,
    string TargetOs,
    string TargetArch,
    string? TargetRuntimePackDirectory)
{
    public static readonly string[] LegalCollectionTypes = ["nativeaot", "crossgen2", "pmi", "run", "run_tiered", "run_pgo", "run_pgo_optrepeat"];

    private static readonly string[] s_validArches = ["x64", "x86", "arm", "arm64", "loongarch64", "riscv64", "wasm"];

    /// <summary>Collections are always set up for a Checked JIT.</summary>
    public string BuildType => "Checked";

    public static Settings Create(
        string collectionType,
        string collectionName,
        string payloadDirectory,
        string sourceDirectory,
        string coreRootDirectory,
        string releaseCoreRootDirectory,
        string arch,
        string platform,
        string? mchFileTag,
        string? inputDirectory,
        string? maxSize,
        bool publicQueues,
        string? targetOs,
        string? targetArch,
        string? targetRuntimePackDirectory)
    {
        if (!s_validArches.Contains(arch))
        {
            throw new ArgumentValidationException($"Unknown arch {arch}.\nSupported architectures: {string.Join(", ", s_validArches)}");
        }

        payloadDirectory = Path.GetFullPath(payloadDirectory);

        if (!Directory.Exists(sourceDirectory))
        {
            throw new ArgumentValidationException("source_directory doesn't exist");
        }

        sourceDirectory = Path.GetFullPath(sourceDirectory);
        if (!Directory.Exists(Path.Combine(sourceDirectory, "src", "coreclr", "scripts")))
        {
            throw new ArgumentValidationException($"Specified directory {sourceDirectory} doesn't looks like a source directory");
        }

        if (!Directory.Exists(coreRootDirectory))
        {
            throw new ArgumentValidationException("core_root_directory doesn't exist");
        }

        if (!Directory.Exists(releaseCoreRootDirectory))
        {
            throw new ArgumentValidationException("release_core_root_directory doesn't exist");
        }

        if (!LegalCollectionTypes.Contains(collectionType))
        {
            throw new ArgumentValidationException("Please specify one of the allowed collection types: " + string.Join(" ", LegalCollectionTypes));
        }

        if (collectionType is "pmi" or "crossgen2" && !Directory.Exists(inputDirectory))
        {
            throw new ArgumentValidationException("input_directory doesn't exist");
        }

        long maxSizeBytes = maxSize is { Length: > 0 } && maxSize.All(char.IsDigit) ? long.Parse(maxSize) * 1000 * 1000 : 0;
        if (collectionType is "pmi" or "crossgen2" or "nativeaot" && maxSizeBytes <= 0)
        {
            throw new ArgumentValidationException("Please enter valid positive numeric max_size");
        }

        targetOs = string.IsNullOrEmpty(targetOs) ? platform : targetOs;
        targetArch = string.IsNullOrEmpty(targetArch) ? arch : targetArch;

        bool isCrossTargetCrossgen2 = collectionType == "crossgen2" && (targetOs != platform || targetArch != arch);
        if (isCrossTargetCrossgen2 && !Directory.Exists(targetRuntimePackDirectory))
        {
            throw new ArgumentValidationException("target_runtime_pack_directory is required for cross-target crossgen2 collections and must exist");
        }

        return new Settings(
            collectionType,
            collectionName,
            payloadDirectory,
            sourceDirectory,
            Path.GetFullPath(coreRootDirectory),
            Path.GetFullPath(releaseCoreRootDirectory),
            arch,
            platform,
            mchFileTag,
            inputDirectory is null ? null : Path.GetFullPath(inputDirectory),
            maxSizeBytes,
            publicQueues,
            targetOs,
            targetArch,
            targetRuntimePackDirectory is null ? null : Path.GetFullPath(targetRuntimePackDirectory));
    }
}

sealed class CollectSetup(Settings settings)
{
    private const int MaxFilesCount = 1500;

    private const string DriverName = "superpmi-driver";

    private static readonly string[] s_directoriesToIgnore =
    [
        "runtimes", // This appears to be the result of a nuget package that includes a bunch of native code
    ];

    private static readonly string[] s_nativeBinariesToIgnore =
    [
        "api-ms-win-core-console-l1-1-0.dll",
        "api-ms-win-core-datetime-l1-1-0.dll",
        "api-ms-win-core-debug-l1-1-0.dll",
        "api-ms-win-core-errorhandling-l1-1-0.dll",
        "api-ms-win-core-file-l1-1-0.dll",
        "api-ms-win-core-file-l1-2-0.dll",
        "api-ms-win-core-file-l2-1-0.dll",
        "api-ms-win-core-handle-l1-1-0.dll",
        "api-ms-win-core-heap-l1-1-0.dll",
        "api-ms-win-core-interlocked-l1-1-0.dll",
        "api-ms-win-core-libraryloader-l1-1-0.dll",
        "api-ms-win-core-localization-l1-2-0.dll",
        "api-ms-win-core-memory-l1-1-0.dll",
        "api-ms-win-core-namedpipe-l1-1-0.dll",
        "api-ms-win-core-processenvironment-l1-1-0.dll",
        "api-ms-win-core-processthreads-l1-1-0.dll",
        "api-ms-win-core-processthreads-l1-1-1.dll",
        "api-ms-win-core-profile-l1-1-0.dll",
        "api-ms-win-core-rtlsupport-l1-1-0.dll",
        "api-ms-win-core-string-l1-1-0.dll",
        "api-ms-win-core-synch-l1-1-0.dll",
        "api-ms-win-core-synch-l1-2-0.dll",
        "api-ms-win-core-sysinfo-l1-1-0.dll",
        "api-ms-win-core-timezone-l1-1-0.dll",
        "api-ms-win-core-util-l1-1-0.dll",
        "api-ms-win-crt-conio-l1-1-0.dll",
        "api-ms-win-crt-convert-l1-1-0.dll",
        "api-ms-win-crt-environment-l1-1-0.dll",
        "api-ms-win-crt-filesystem-l1-1-0.dll",
        "api-ms-win-crt-heap-l1-1-0.dll",
        "api-ms-win-crt-locale-l1-1-0.dll",
        "api-ms-win-crt-math-l1-1-0.dll",
        "api-ms-win-crt-multibyte-l1-1-0.dll",
        "api-ms-win-crt-private-l1-1-0.dll",
        "api-ms-win-crt-process-l1-1-0.dll",
        "api-ms-win-crt-runtime-l1-1-0.dll",
        "api-ms-win-crt-stdio-l1-1-0.dll",
        "api-ms-win-crt-string-l1-1-0.dll",
        "api-ms-win-crt-time-l1-1-0.dll",
        "api-ms-win-crt-utility-l1-1-0.dll",
        "clretwrc.dll",
        "clrgc.dll",
        "clrjit.dll",
        "clrjit_universal_arm_arm.dll",
        "clrjit_universal_arm_arm64.dll",
        "clrjit_universal_arm_x64.dll",
        "clrjit_universal_arm_x86.dll",
        "clrjit_universal_arm64_arm64.dll",
        "clrjit_universal_arm64_x64.dll",
        "clrjit_unix_arm_arm.dll",
        "clrjit_unix_arm_arm64.dll",
        "clrjit_unix_arm_x64.dll",
        "clrjit_unix_arm_x86.dll",
        "clrjit_unix_arm64_arm64.dll",
        "clrjit_unix_arm64_x64.dll",
        "clrjit_unix_armel_arm.dll",
        "clrjit_unix_armel_arm64.dll",
        "clrjit_unix_armel_x64.dll",
        "clrjit_unix_armel_x86.dll",
        "clrjit_unix_osx_arm64_arm64.dll",
        "clrjit_unix_osx_arm64_x64.dll",
        "clrjit_unix_x64_arm64.dll",
        "clrjit_unix_x64_x64.dll",
        "clrjit_win_arm_arm.dll",
        "clrjit_win_arm_arm64.dll",
        "clrjit_win_arm_x64.dll",
        "clrjit_win_arm_x86.dll",
        "clrjit_win_arm64_arm64.dll",
        "clrjit_win_arm64_x64.dll",
        "clrjit_win_x64_arm64.dll",
        "clrjit_win_x64_x64.dll",
        "clrjit_win_x86_arm.dll",
        "clrjit_win_x86_arm64.dll",
        "clrjit_win_x86_x64.dll",
        "clrjit_win_x86_x86.dll",
        "coreclr.dll",
        "CoreConsole.exe",
        "coredistools.dll",
        "CoreRun.exe",
        "CoreShim.dll",
        "createdump.exe",
        "crossgen.exe",
        "crossgen2.exe",
        "dbgshim.dll",
        "e_sqlite3.dll",
        "FileCheck.exe",
        "ilasm.exe",
        "ilc.exe",
        "ildasm.exe",
        "jitinterface_arm.dll",
        "jitinterface_arm64.dll",
        "jitinterface_x64.dll",
        "jitinterface_x86.dll",
        "KernelTraceControl.dll",
        "KernelTraceControl.Win61.dll",
        "llvm-mca.exe",
        "mcs.exe",
        "Microsoft.DiaSymReader.Native.dll",
        "Microsoft.DiaSymReader.Native.amd64.dll",
        "Microsoft.DiaSymReader.Native.x86.dll",
        "mscordaccore.dll",
        "mscordbi.dll",
        "mscorrc.dll",
        "msdia140.dll",
        "msquic.dll",
        "msvcp140.dll",
        "NativeLibrary.dll",
        "R2RDump.exe",
        "R2RTest.exe",
        "sni.dll",
        "SuperFileCheck.exe",
        "superpmi-driver.exe",
        "superpmi-shim-collector.dll",
        "superpmi-shim-counter.dll",
        "superpmi-shim-simple.dll",
        "superpmi.exe",
        "System.CommandLine.resources.dll", // Managed, but uninteresting
        "System.IO.Compression.Native.dll",
        "ucrtbase.dll",
        "UnloadableAssembly.dll",
        "vcruntime140.dll",
        "vcruntime140_1.dll",
        "xunit.console.exe",
    ];

    // Managed Core_Root assemblies that are not staged for cross-target crossgen2 collections:
    // COM interop wrappers and out-of-band libraries that only support Windows (or other
    // non-browser platforms), whose code isn't representative of what runs on the target.
    private static readonly string[] s_coreRootAssembliesToIgnoreForCrossTarget =
    [
        "Dia2Lib.dll",
        "Microsoft.DiaSymReader.dll",
        "Microsoft.Extensions.Hosting.WindowsServices.dll",
        "Microsoft.Extensions.Logging.EventLog.dll",
        "Microsoft.Win32.Registry.AccessControl.dll",
        "Microsoft.Win32.SystemEvents.dll",
        "System.Data.Odbc.dll",
        "System.Data.OleDb.dll",
        "System.Diagnostics.EventLog.dll",
        "System.Diagnostics.EventLog.Messages.dll",
        "System.Diagnostics.PerformanceCounter.dll",
        "System.DirectoryServices.dll",
        "System.DirectoryServices.AccountManagement.dll",
        "System.DirectoryServices.Protocols.dll",
        "System.IO.Ports.dll",
        "System.Management.dll",
        "System.Net.Http.WinHttpHandler.dll",
        "System.Security.Cryptography.ProtectedData.dll",
        "System.ServiceProcess.ServiceController.dll",
        "System.Speech.dll",
        "System.Windows.Extensions.dll",
        "TraceReloggerLib.dll",
    ];

    // Test infrastructure assemblies that are copied next to every test in the coreclr test
    // build. Cross-target coreclr_tests collections stage one copy as a crossgen2 reference
    // rather than compiling each copy.
    private static readonly string[] s_coreclrTestInfrastructureAssemblies =
    [
        "TestLibrary.dll",
        "XUnitWrapperLibrary.dll",
    ];

    private static readonly bool s_isWindows = OperatingSystem.IsWindows();

    public void Run()
    {
        string sourceDirectory = settings.SourceDirectory;
        string? inputDirectory = settings.InputDirectory;

        // A cross-target collection runs the tools on the host but compiles for a different
        // OS/architecture (e.g. crossgen2 on windows/x64 producing browser/wasm code).
        bool isCrossTargetCollection = settings.TargetOs != settings.Platform || settings.TargetArch != settings.Arch;

        Directory.CreateDirectory(settings.PayloadDirectory);

        string correlationPayloadDirectory = Path.Combine(settings.PayloadDirectory, "correlation");
        string workitemPayloadDirectory = Path.Combine(settings.PayloadDirectory, "workitem");
        string testsDirectory = Path.Combine(sourceDirectory, "src", "tests");

        // Correlation payload directories (sent to every Helix machine).
        // Currently, all the Core_Root files, superpmi-driver, and pmi.dll go in the same place.
        string superpmiDstDirectory = Path.Combine(correlationPayloadDirectory, "superpmi");
        string coreRootDstDirectory = superpmiDstDirectory;

        // input_artifacts is only used for pmi/crossgen2/nativeaot collections.
        string inputArtifacts = "";

        // Name of the folder in the correlation payload holding the crossgen2 reference
        // assemblies; only set for cross-target crossgen2 collections.
        string crossgen2ReferenceDirName = "";

        string arch = settings.Arch;
        string platformName = settings.Platform.ToLowerInvariant();
        const string HelixSourcePrefix = "official";
        string helixQueue = GetHelixQueue(platformName, arch, settings.PublicQueues);

        // Benchmarks and cross-target crossgen2 collections run release runtime bits with a checked JIT.
        bool useReleaseCoreRoot = settings.CollectionName is "benchmarks" or "realworld" or "aspnet2"
            || (settings.CollectionType == "crossgen2" && isCrossTargetCollection);
        string coreRootSourceDirectory = useReleaseCoreRoot ? settings.ReleaseCoreRootDirectory : settings.CoreRootDirectory;
        string productDirectory = Path.Combine(sourceDirectory, "artifacts", "bin", "coreclr",
            $"{settings.Platform}.{arch}.{(useReleaseCoreRoot ? "Release" : settings.BuildType)}");

        CopySuperPmiDriver([coreRootSourceDirectory, productDirectory], superpmiDstDirectory, platformName);

        Func<string, bool> acceptableCopy;
        if (platformName == "windows")
        {
            string[] acceptableExtensions = [".py", ".dll", ".exe", ".json", ".txt", ".xml", ".exports"];
            acceptableCopy = path => acceptableExtensions.Any(path.EndsWith);
        }
        else
        {
            List<string> acceptableExtensions = [".py", ".dll", ".json", ".txt", ".xml", ".exports", platformName == "linux" ? ".so" : ".dylib"];
            if (platformName == "linux")
            {
                acceptableExtensions.Add(".so.1");
            }

            // Need to accept files without any extension, which is how executable file's names look.
            acceptableCopy = path => !Path.GetFileName(path).Contains('.') || acceptableExtensions.Any(path.EndsWith);
        }

        if (useReleaseCoreRoot)
        {
            // Create a directory with release runtime bits and a checked JIT. For a cross-target crossgen2
            // collection (e.g. browser/wasm), the release Core_Root is for the host (crossgen2 itself) and the
            // checked JIT is the cross-targeting one, so SPMI collections include JIT asserts. The assemblies
            // crossgen2 consumes are the release target-built ones staged below.
            string jitName = settings.CollectionType == "crossgen2" && isCrossTargetCollection
                ? DetermineJitName(settings.Platform, settings.TargetOs, arch, settings.TargetArch)
                : DetermineJitName(settings.Platform, settings.Platform, arch, arch);
            Console.WriteLine($"Copying {settings.ReleaseCoreRootDirectory} -> {coreRootDstDirectory}");
            CopyDirectory(settings.ReleaseCoreRootDirectory, coreRootDstDirectory, verboseOutput: true, match: acceptableCopy);
            Console.WriteLine($"Copying checked {jitName} -> {coreRootDstDirectory}");
            CopyFiles(settings.CoreRootDirectory, coreRootDstDirectory, [Path.Combine(settings.CoreRootDirectory, jitName)]);
        }
        else
        {
            Console.WriteLine($"Copying {settings.CoreRootDirectory} -> {coreRootDstDirectory}");
            CopyDirectory(settings.CoreRootDirectory, coreRootDstDirectory, verboseOutput: true, match: acceptableCopy);
        }

        if (settings.CollectionName is "benchmarks" or "realworld")
        {
            SetupBenchmark(workitemPayloadDirectory);
        }
        else if (settings.CollectionName is "aspnet2" or "aspire")
        {
            // Nothing to prepare for aspnet2/aspire, their collection commands are fully self-contained.
            Directory.CreateDirectory(workitemPayloadDirectory);
        }
        else
        {
            // Setup for pmi/crossgen2/nativeaot runs

            // libraries_tests have a lot of dependencies between the *.Tests.dll files; copy everything to
            // Core_Root so the references are present in Core_Root for every partition, avoiding Reflection errors.
            if (settings.CollectionName == "libraries_tests")
            {
                string librariesTestsDirectory = inputDirectory ?? throw new SetupException("-input_directory is required for the 'libraries_tests' collection.");
                MakeReadable(librariesTestsDirectory);
                Console.WriteLine($"Copying {librariesTestsDirectory} -> {coreRootDstDirectory}");
                CopyDirectory(librariesTestsDirectory, coreRootDstDirectory, verboseOutput: true, match: acceptableCopy);
            }

            // We need the PMI tool if we're doing a PMI collection. We could download a cached copy from Azure DevOps JIT blob
            // storage, but instead we clone and build jitutils to build pmi.dll.
            if (settings.CollectionType == "pmi")
            {
                BuildPmi(coreRootDstDirectory);
            }

            if (settings.CollectionType == "nativeaot")
            {
                string buildFile = s_isWindows ? "build.cmd" : "build.sh";
                RunCommand([Path.Combine(sourceDirectory, buildFile), "Tools.ILLink", "-arch", arch, "-c", settings.BuildType]);
                RunCommand([Path.Combine(testsDirectory, buildFile), "nativeaot", arch, settings.BuildType, "tree", "nativeaot/SmokeTests"], sourceDirectory);
            }

            // NOTE: we can't use the build machine ".dotnet" to run on all platforms. E.g., the Windows x86 build uses a
            // Windows x64 .dotnet\dotnet.exe that can't load a 32-bit shim. Thus, we always use corerun from Core_Root to invoke crossgen2.

            inputArtifacts = Path.Combine(workitemPayloadDirectory, "collectAssembliesDirectory", settings.CollectionName);

            List<string> excludeDirectories = [.. s_directoriesToIgnore];
            if (settings.CollectionName == "coreclr_tests")
            {
                excludeDirectories.Add("Core_Root");
            }

            List<string> excludeFiles = [.. s_nativeBinariesToIgnore];
            bool keepDirectoriesTogether = false;
            if (settings.CollectionType == "crossgen2")
            {
                Console.WriteLine("Adding exclusions for crossgen2");
                // Currently, trying to crossgen2 R2RTest\Microsoft.Build.dll causes a pop-up failure, so exclude it.
                excludeFiles.Add("Microsoft.Build.dll");
            }

            if (settings.CollectionName == "libraries_tests")
            {
                // libraries_tests artifacts contains files from core_root folder. Exclude them.
                excludeFiles.AddRange(Directory.EnumerateFiles(settings.CoreRootDirectory)
                    .Select(Path.GetFileName)
                    .Where(name => name!.EndsWith(".dll", StringComparison.Ordinal) || name.EndsWith(".exe", StringComparison.Ordinal))!);
            }

            if (settings.CollectionName == "smoke_tests" && settings.CollectionType != "nativeaot")
            {
                throw new SetupException("Collection 'smoke_tests' is only available for 'nativeaot' collections.");
            }

            if (settings.CollectionType == "crossgen2" && isCrossTargetCollection)
            {
                // A cross-target crossgen2 collection compiles assemblies built for the target,
                // not the host Core_Root, and resolves references against them. Stage the target's
                // assembly set into a single flat directory: the managed assemblies of its CoreCLR
                // runtime pack (lib/<tfm>/*.dll plus native/System.Private.CoreLib.dll), plus the
                // portable non-framework IL that Core_Root carries (Roslyn, TraceEvent, xunit, the
                // out-of-band libraries, ...), which host `libraries` collections compile as well.
                string targetAssembliesDirectory = Path.Combine(workitemPayloadDirectory, "target_assemblies");
                Console.WriteLine($"Staging target assemblies from {settings.TargetRuntimePackDirectory} -> {targetAssembliesDirectory}");
                StageRuntimePackAssemblies(settings.TargetRuntimePackDirectory!, targetAssembliesDirectory);
                HashSet<string> frameworkSimpleNames = [.. Directory.EnumerateFileSystemEntries(targetAssembliesDirectory).Select(GetAssemblySimpleName)];
                Console.WriteLine($"Staging non-framework Core_Root assemblies from {settings.ReleaseCoreRootDirectory} -> {targetAssembliesDirectory}");
                StageCoreRootExtraAssemblies(settings.ReleaseCoreRootDirectory, targetAssembliesDirectory, frameworkSimpleNames);

                // crossgen2 has to resolve references against the target's assemblies rather than
                // the host Core_Root, so stage a full copy into the correlation payload, which every
                // Helix work item sees. superpmi-collect.proj turns `Crossgen2ReferenceDirName`
                // into the collect command's -crossgen2_reference_directory.
                crossgen2ReferenceDirName = "crossgen2References";
                string crossgen2ReferenceDirectory = Path.Combine(coreRootDstDirectory, crossgen2ReferenceDirName);
                Console.WriteLine($"Copying {targetAssembliesDirectory} -> {crossgen2ReferenceDirectory}");
                CopyDirectory(targetAssembliesDirectory, crossgen2ReferenceDirectory, verboseOutput: false, match: path => path.EndsWith(".dll", StringComparison.Ordinal));

                if (settings.CollectionName == "libraries")
                {
                    // Collect over the whole staged target assembly set.
                    inputDirectory = targetAssembliesDirectory;
                }
                else if (settings.CollectionName == "coreclr_tests")
                {
                    // Collect over the test assemblies under input_directory. Every test directory
                    // carries its own copy of the test infrastructure; stage one copy of it as a
                    // reference, and don't compile copies of anything that is already a reference
                    // (the `libraries` collection covers those).
                    Console.WriteLine($"Staging coreclr test infrastructure assemblies from {inputDirectory} -> {crossgen2ReferenceDirectory}");
                    StageCoreclrTestInfrastructureAssemblies(inputDirectory!, crossgen2ReferenceDirectory);
                    excludeFiles.AddRange(Directory.EnumerateFileSystemEntries(crossgen2ReferenceDirectory)
                        .Select(path => Path.GetFileName(path))
                        .Where(name => name.EndsWith(".dll", StringComparison.Ordinal)));

                    // The Arm and x86 hardware intrinsics tests are large and on wasm mostly compile
                    // their software fallbacks; keep the General and Wasm ones.
                    string hardwareIntrinsicsDirectory = Path.Combine(inputDirectory!, "HardwareIntrinsics");
                    if (Directory.Exists(hardwareIntrinsicsDirectory))
                    {
                        excludeDirectories.AddRange(Directory.EnumerateFileSystemEntries(hardwareIntrinsicsDirectory)
                            .Select(path => Path.GetFileName(path))
                            .Where(name => Regex.IsMatch(name, "^(HardwareIntrinsics_)?(Arm|X86)"))
                            .Select(name => "HardwareIntrinsics/" + name));
                    }

                    // crossgen2 resolves a test's other dependencies from its own directory, so don't
                    // split directories across work items.
                    keepDirectoriesTogether = true;
                }
                else
                {
                    throw new SetupException($"Cross-target crossgen2 collections support only the 'libraries' and 'coreclr_tests' collections, not '{settings.CollectionName}'");
                }
            }

            PartitionFiles(
                inputDirectory ?? throw new SetupException($"-input_directory is required for '{settings.CollectionType}' collections."),
                inputArtifacts,
                settings.MaxSize,
                excludeDirectories,
                excludeFiles,
                keepDirectoriesTogether);
        }

        Console.WriteLine("Setting pipeline variables:");
        SetPipelineVariable("CorrelationPayloadDirectory", correlationPayloadDirectory);
        SetPipelineVariable("WorkItemDirectory", workitemPayloadDirectory);
        SetPipelineVariable("InputArtifacts", inputArtifacts);
        SetPipelineVariable("Python", s_isWindows ? "py -3" : "python3");
        SetPipelineVariable("Architecture", arch);
        SetPipelineVariable("Queue", helixQueue);
        SetPipelineVariable("HelixSourcePrefix", HelixSourcePrefix);
        SetPipelineVariable("MchFileTag", settings.MchFileTag ?? "None");
        SetPipelineVariable("TargetOS", settings.TargetOs);
        SetPipelineVariable("TargetArchitecture", settings.TargetArch);
        SetPipelineVariable("Crossgen2ReferenceDirName", crossgen2ReferenceDirName);
    }

    private static string GetHelixQueue(string platformName, string arch, bool publicQueues) => (publicQueues, platformName, arch) switch
    {
        (true, "windows", "arm64") => "Windows.11.Arm64.Open",
        (true, "windows", _) => "Windows.10.Amd64.Open",
        (true, "linux", "arm") => "(Debian.12.Arm32.Open)AzureLinux.4.Arm64.Open@mcr.microsoft.com/dotnet-buildtools/prereqs:debian-12-helix-arm32v7",
        (true, "linux", "arm64") => "(AzureLinux.4.Arm64.Open)AzureLinux.4.Arm64.Open@mcr.microsoft.com/dotnet-buildtools/prereqs:azurelinux-4.0-helix-arm64v8@sha256:58b4dcd230283f19a9596095ab1d994f88397e800679a523785cb8310689e22a",
        (true, "linux", _) => "azurelinux.4.amd64.open",
        (true, "osx", "arm64") => "OSX.26.Arm64.Open",
        (true, "osx", _) => "OSX.15.Amd64.Open",
        (false, "windows", "arm64") => "Windows.11.Arm64",
        (false, "windows", _) => "Windows.10.Amd64.X86.Rt",
        (false, "linux", "arm") => "(Debian.12.Arm32)AzureLinux.4.Arm64@mcr.microsoft.com/dotnet-buildtools/prereqs:debian-12-helix-arm32v7",
        (false, "linux", "arm64") => "(AzureLinux.4.Arm64)AzureLinux.4.Arm64@mcr.microsoft.com/dotnet-buildtools/prereqs:azurelinux-4.0-helix-arm64v8@sha256:58b4dcd230283f19a9596095ab1d994f88397e800679a523785cb8310689e22a",
        (false, "linux", _) => "azurelinux.4.amd64",
        (false, "osx", "arm64") => "OSX.26.Arm64",
        (false, "osx", _) => "OSX.15.Amd64",
        _ => throw new SetupException($"No Helix queue is defined for platform '{platformName}'."),
    };

    /// <summary>
    /// Copies superpmi-driver and its symbols into the correlation payload from the first of
    /// <paramref name="searchDirectories"/> that has it. It's built for the target, like superpmi and mcs.
    /// </summary>
    private static void CopySuperPmiDriver(IReadOnlyList<string> searchDirectories, string destination, string platformName)
    {
        string executableName = platformName == "windows" ? DriverName + ".exe" : DriverName;
        string? sourceDirectory = searchDirectories.FirstOrDefault(directory => File.Exists(Path.Combine(directory, executableName)))
            ?? throw new SetupException($"Cannot find {executableName} in {string.Join(" or ", searchDirectories)}");

        List<string> files = [.. new[] { executableName, DriverName + ".pdb", DriverName + ".dbg", DriverName + ".dwarf" }
            .Select(name => Path.Combine(sourceDirectory, name))
            .Where(File.Exists)];
        Console.WriteLine($"Copying {DriverName} from {sourceDirectory} -> {destination}");
        CopyFiles(sourceDirectory, destination, files);

        string dsymDirectory = Path.Combine(sourceDirectory, DriverName + ".dSYM");
        if (Directory.Exists(dsymDirectory))
        {
            CopyDirectory(dsymDirectory, Path.Combine(destination, DriverName + ".dSYM"));
        }
    }

    private static void SetupBenchmark(string workitemDirectory)
    {
        string performanceDirectory = Path.Combine(workitemDirectory, "performance");
        RunCommand(["git", "clone", "--quiet", "--depth", "1", "https://github.com/dotnet/performance", performanceDirectory]);

        string gitDirectory = Path.Combine(performanceDirectory, ".git");
        try
        {
            DeleteDirectory(gitDirectory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Warning: failed to remove directory \"{gitDirectory}\": {e.Message}");
        }
    }

    private void BuildPmi(string coreRootDstDirectory)
    {
        string jitutilsDirectory = Directory.CreateTempSubdirectory().FullName;
        string previousDirectory = Environment.CurrentDirectory;
        Environment.CurrentDirectory = jitutilsDirectory;
        try
        {
            RunCommand(["git", "clone", "--quiet", "--depth", "1", "https://github.com/dotnet/jitutils", jitutilsDirectory]);

            // Make sure ".dotnet" directory exists, by running the script at least once
            string dotnetScriptPath = Path.Combine(settings.SourceDirectory, s_isWindows ? "dotnet.cmd" : "dotnet.sh");
            RunCommand([dotnetScriptPath, "--info"], jitutilsDirectory);

            // Set dotnet path to run build
            Environment.SetEnvironmentVariable("PATH", Path.Combine(settings.SourceDirectory, ".dotnet") + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"));
            RunCommand([Path.Combine(jitutilsDirectory, s_isWindows ? "build.cmd" : "build.sh"), "-p"], jitutilsDirectory);

            string binDirectory = Path.Combine(jitutilsDirectory, "bin");
            CopyFiles(binDirectory, coreRootDstDirectory, [Path.Combine(binDirectory, "pmi.dll")]);
        }
        catch (UnauthorizedAccessException e)
        {
            Console.WriteLine($"Ignoring PermissionError: {e.Message}");
        }
        finally
        {
            Environment.CurrentDirectory = previousDirectory;
            try
            {
                DeleteDirectory(jitutilsDirectory);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"Warning: failed to remove directory \"{jitutilsDirectory}\": {e.Message}");
            }
        }
    }

    /// <summary>Gives the owner rwx and group/other read on everything under <paramref name="folderName"/>.</summary>
    private static void MakeReadable(string folderName)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        const UnixFileMode Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
        Console.WriteLine("Inside make_readable");
        RunCommand(["ls", "-l", folderName]);
        foreach ((string directory, List<string> directories, List<string> files) in Walk(folderName))
        {
            foreach (string name in directories.Concat(files))
            {
                File.SetUnixFileMode(Path.Combine(directory, name), Mode);
            }
        }

        RunCommand(["ls", "-l", folderName]);
    }

    /// <summary>All the .dll/.exe/.ilc.rsp/.xml/.exports files under <paramref name="sourceDirectory"/>, largest first.</summary>
    private static List<(string Path, long Size)> GetFilesSortedBySize(string sourceDirectory, IReadOnlyList<string> excludeDirectories, IReadOnlyList<string> excludeFiles)
    {
        // Names containing '/' are paths relative to sourceDirectory, and exclude only that directory.
        bool IsExcludedDirectory(string parent, string name) =>
            excludeDirectories.Contains(name)
            || excludeDirectories.Contains(Path.GetRelativePath(sourceDirectory, Path.Combine(parent, name)).Replace(Path.DirectorySeparatorChar, '/'));

        string[] extensions = [".dll", ".exe", ".ilc.rsp", ".xml", ".exports"];
        HashSet<string> excludeFilesLower = [.. excludeFiles.Select(name => name.ToLowerInvariant())];
        List<(string Path, long Size)> files = [];
        foreach ((string directory, List<string> directories, List<string> names) in Walk(sourceDirectory))
        {
            directories.RemoveAll(name => IsExcludedDirectory(directory, name));
            foreach (string name in names)
            {
                if (excludeFilesLower.Contains(name.ToLowerInvariant()))
                {
                    continue;
                }

                string path = Path.Combine(directory, name);
                if (!IsFile(path) || !extensions.Any(extension => name.EndsWith(extension, StringComparison.Ordinal)))
                {
                    continue;
                }

                files.Add((path, GetFileSize(path)));
            }
        }

        return [.. files.OrderByDescending(file => file.Size)];
    }

    /// <summary>
    /// Divides the groups of files (each listed with its total size, largest first) into buckets of less than
    /// <paramref name="maxSize"/> bytes and <see cref="MaxFilesCount"/> files, first fit. A group that doesn't
    /// fit in an empty bucket gets a bucket of its own.
    /// </summary>
    private static List<List<(string[] Files, long Size)>> FirstFit(IReadOnlyList<(string[] Files, long Size)> sortedBySize, long maxSize)
    {
        List<List<(string[] Files, long Size)>> partitions = [];
        List<long> partitionSizes = [];
        List<int> partitionFileCounts = [];
        foreach ((string[] files, long size) group in sortedBySize)
        {
            int index = -1;
            if (group.size < maxSize)
            {
                for (int i = 0; i < partitions.Count; i++)
                {
                    if (partitionSizes[i] + group.size < maxSize && partitionFileCounts[i] < MaxFilesCount)
                    {
                        index = i;
                        break;
                    }
                }
            }

            if (index < 0)
            {
                partitions.Add([]);
                partitionSizes.Add(0);
                partitionFileCounts.Add(0);
                index = partitions.Count - 1;
            }

            partitions[index].Add(group);
            partitionSizes[index] += group.size;
            partitionFileCounts[index] += group.files.Length;
        }

        long totalSize = 0;
        for (int i = 0; i < partitions.Count; i++)
        {
            Console.WriteLine($"Partition {i}: {partitionFileCounts[i]} files with {partitionSizes[i]} bytes.");
            totalSize += partitionSizes[i];
        }

        Console.WriteLine($"Total {partitions.Count} partitions with {totalSize} bytes.");
        return partitions;
    }

    /// <summary>
    /// Copies the files under <paramref name="sourceDirectory"/> into buckets of about <paramref name="maxSize"/> bytes,
    /// <paramref name="destinationDirectory"/>/&lt;N&gt;/binaries. With <paramref name="keepDirectoriesTogether"/>, all the
    /// files of a directory go to the same bucket, e.g. so a test ships with the dependencies copied next to it.
    /// </summary>
    private static void PartitionFiles(string sourceDirectory, string destinationDirectory, long maxSize, IReadOnlyList<string> excludeDirectories,
        IReadOnlyList<string> excludeFiles, bool keepDirectoriesTogether)
    {
        Console.WriteLine($"Partitioning files from {sourceDirectory} to {destinationDirectory}");
        List<(string Path, long Size)> sortedBySize = GetFilesSortedBySize(sourceDirectory, excludeDirectories, excludeFiles);
        List<(string[] Files, long Size)> groups = keepDirectoriesTogether
            ? [.. sortedBySize
                .GroupBy(file => Path.GetDirectoryName(file.Path))
                .Select(directory => (Files: directory.Select(file => file.Path).ToArray(), Size: directory.Sum(file => file.Size)))
                .OrderByDescending(group => group.Size)]
            : [.. sortedBySize.Select(file => (new[] { file.Path }, file.Size))];

        List<List<(string[] Files, long Size)>> partitions = FirstFit(groups, maxSize);
        for (int index = 0; index < partitions.Count; index++)
        {
            string currentDestination = Path.Combine(destinationDirectory, index.ToString(), "binaries");
            CopyFiles(sourceDirectory, currentDestination, [.. partitions[index].SelectMany(group => group.Files)]);
        }
    }

    /// <summary>
    /// Stages the managed assemblies of a CoreCLR runtime pack into a single flat directory. In a runtime pack the
    /// shared framework libraries live under lib/&lt;tfm&gt; while System.Private.CoreLib.dll lives under native;
    /// crossgen2 wants them all in one place, both as the set of assemblies to compile and as the reference set.
    /// </summary>
    private static void StageRuntimePackAssemblies(string runtimePackRidDirectory, string destinationDirectory)
    {
        string libDirectory = Path.Combine(runtimePackRidDirectory, "lib");
        if (!Directory.Exists(libDirectory))
        {
            throw new SetupException("Cannot find runtime pack lib directory " + libDirectory);
        }

        // Require a single target framework rather than guessing which assembly set to use.
        List<string> tfmDirectories = [.. Directory.EnumerateDirectories(libDirectory).Order(StringComparer.Ordinal)];
        if (tfmDirectories.Count == 0)
        {
            throw new SetupException("Cannot find a target framework directory under " + libDirectory);
        }

        if (tfmDirectories.Count > 1)
        {
            throw new SetupException($"Expected one target framework directory under {libDirectory}; found: {string.Join(", ", tfmDirectories.Select(Path.GetFileName))}");
        }

        string tfmDirectory = tfmDirectories[0];
        string corelibPath = Path.Combine(runtimePackRidDirectory, "native", "System.Private.CoreLib.dll");
        if (!File.Exists(corelibPath))
        {
            throw new SetupException("Cannot find System.Private.CoreLib.dll at " + corelibPath);
        }

        Directory.CreateDirectory(destinationDirectory);
        List<string> assemblies = [.. Directory.EnumerateFiles(tfmDirectory)
            .Where(path => path.EndsWith(".dll", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];
        CopyFiles(tfmDirectory, destinationDirectory, assemblies);
        CopyFiles(Path.GetDirectoryName(corelibPath)!, destinationDirectory, [corelibPath]);
    }

    /// <summary>
    /// Stages the managed assemblies at the top level of Core_Root that aren't part of the target's shared framework
    /// (<paramref name="excludeSimpleNames"/>) into a flat directory. Host `libraries` crossgen2 collections compile
    /// all of Core_Root, which besides the shared framework holds a lot of portable IL (Roslyn, TraceEvent, FSharp.Core,
    /// Newtonsoft.Json, xunit, the out-of-band libraries); cross-target collections compile the target's runtime pack
    /// instead, so these are staged to collect over and to resolve references against as well. Only the top level is
    /// considered so assembly simple names stay unique; subdirectories hold copies of tools and their dependencies.
    /// </summary>
    private static void StageCoreRootExtraAssemblies(string coreRootDirectory, string destinationDirectory, HashSet<string> excludeSimpleNames)
    {
        HashSet<string> ignored = [.. s_coreRootAssembliesToIgnoreForCrossTarget.Concat(s_nativeBinariesToIgnore).Select(GetAssemblySimpleName)];
        List<string> assemblies = [];
        foreach (string path in Directory.EnumerateFileSystemEntries(coreRootDirectory).Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileName(path);
            if (!name.EndsWith(".dll", StringComparison.Ordinal) || name.EndsWith(".resources.dll", StringComparison.Ordinal) || !IsFile(path))
            {
                continue;
            }

            string simpleName = GetAssemblySimpleName(name);
            if (excludeSimpleNames.Contains(simpleName) || ignored.Contains(simpleName) || !IsManagedAssembly(path))
            {
                continue;
            }

            assemblies.Add(path);
        }

        Directory.CreateDirectory(destinationDirectory);
        CopyFiles(coreRootDirectory, destinationDirectory, assemblies);
    }

    /// <summary>Stages one copy of each coreclr test infrastructure assembly found in the test tree.</summary>
    private static void StageCoreclrTestInfrastructureAssemblies(string testsDirectory, string destinationDirectory)
    {
        HashSet<string> remaining = [.. s_coreclrTestInfrastructureAssemblies.Select(name => name.ToLowerInvariant())];
        List<string> found = [];
        foreach ((string directory, _, List<string> files) in Walk(testsDirectory))
        {
            foreach (string name in files)
            {
                if (remaining.Remove(name.ToLowerInvariant()))
                {
                    found.Add(Path.Combine(directory, name));
                }
            }

            if (remaining.Count == 0)
            {
                break;
            }
        }

        Directory.CreateDirectory(destinationDirectory);
        foreach (string path in found)
        {
            CopyFiles(Path.GetDirectoryName(path)!, destinationDirectory, [path]);
        }
    }

    /// <summary>
    /// Top-down directory walk in directory listing order, like os.walk: yields each directory with its subdirectory
    /// and file names; removing names from the subdirectory list prunes them. Symbolic links to directories are listed
    /// but not walked into.
    /// </summary>
    private static IEnumerable<(string Directory, List<string> Directories, List<string> Files)> Walk(string root)
    {
        List<string> directories = [];
        List<string> files = [];
        try
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(root))
            {
                (Directory.Exists(entry) ? directories : files).Add(Path.GetFileName(entry));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        yield return (root, directories, files);

        foreach (string name in directories)
        {
            string path = Path.Combine(root, name);
            if (new DirectoryInfo(path).LinkTarget is not null)
            {
                continue;
            }

            foreach (var item in Walk(path))
            {
                yield return item;
            }
        }
    }

    private static bool IsFile(string path)
    {
        FileInfo file = new(path);
        return file.Exists && (file.LinkTarget is null || file.ResolveLinkTarget(returnFinalTarget: true) is FileInfo { Exists: true });
    }

    private static long GetFileSize(string path)
    {
        FileInfo file = new(path);
        return file.LinkTarget is not null && file.ResolveLinkTarget(returnFinalTarget: true) is FileInfo target ? target.Length : file.Length;
    }

    private static void DeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(path, recursive: true);
    }

    /// <summary>The file name without directory or extension, lower-cased: the simple name crossgen2 keys a module by.</summary>
    private static string GetAssemblySimpleName(string fileName) => Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();

    /// <summary>Whether the file is a PE image with a CLI header.</summary>
    private static bool IsManagedAssembly(string fileName)
    {
        try
        {
            using FileStream file = File.OpenRead(fileName);
            using BinaryReader reader = new(file);
            if (file.Length < 0x40 || reader.ReadUInt16() != 0x5A4D) // "MZ"
            {
                return false;
            }

            file.Position = 0x3C;
            long peHeaderOffset = reader.ReadUInt32();
            if (peHeaderOffset + 4 + 20 + 2 > file.Length)
            {
                return false;
            }

            file.Position = peHeaderOffset;
            if (reader.ReadUInt32() != 0x00004550) // "PE\0\0"
            {
                return false;
            }

            long optionalHeaderOffset = peHeaderOffset + 4 + 20;
            file.Position = optionalHeaderOffset;
            long dataDirectoryOffset = reader.ReadUInt16() switch
            {
                0x10B => optionalHeaderOffset + 96, // PE32
                0x20B => optionalHeaderOffset + 112, // PE32+
                _ => -1,
            };

            // The CLI header is data directory entry 14; each entry is 8 bytes.
            long cliHeaderOffset = dataDirectoryOffset + 14 * 8;
            if (dataDirectoryOffset < 0 || cliHeaderOffset + 8 > file.Length)
            {
                return false;
            }

            file.Position = cliHeaderOffset;
            return reader.ReadUInt32() != 0 && reader.ReadUInt32() != 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The JIT file name for the host OS: clrjit.dll / libclrjit.so / libclrjit.dylib, or the cross-compiling
    /// clrjit_{universal|win|unix}_{target_arch}_{host_arch} flavor when targeting a different OS or architecture.
    /// </summary>
    private static string DetermineJitName(string hostOs, string targetOs, string hostArch, string targetArch)
    {
        string baseName = "clrjit";
        if (hostArch != targetArch || hostOs != targetOs)
        {
            string osName = targetArch.StartsWith("arm", StringComparison.Ordinal) || targetArch.StartsWith("wasm", StringComparison.Ordinal) ? "universal"
                : targetOs == "windows" ? "win"
                : targetOs is "osx" or "linux" ? "unix"
                : throw new SetupException("Unknown target OS.");
            baseName = $"clrjit_{osName}_{targetArch}_{hostArch}";
        }

        return hostOs switch
        {
            "osx" => $"lib{baseName}.dylib",
            "linux" => $"lib{baseName}.so",
            "windows" => $"{baseName}.dll",
            _ => throw new SetupException("Unknown host OS."),
        };
    }

    /// <summary>Copies the files accepted by <paramref name="match"/> from source into destination, keeping the directory structure.</summary>
    private static void CopyDirectory(string source, string destination, bool verboseOutput = false, Func<string, bool>? match = null)
    {
        foreach (string item in Directory.EnumerateFileSystemEntries(source))
        {
            string destinationItem = Path.Combine(destination, Path.GetFileName(item));
            if (Directory.Exists(item))
            {
                CopyDirectory(item, destinationItem, verboseOutput, match);
            }
            else if (match is null || match(item))
            {
                if (verboseOutput)
                {
                    Console.WriteLine($"> copy {item} => {destinationItem}");
                }

                try
                {
                    Directory.CreateDirectory(destination);
                    File.Copy(item, destinationItem, overwrite: true);
                }
                catch (UnauthorizedAccessException e)
                {
                    Console.WriteLine($"Ignoring PermissionError: {e.Message}");
                }
            }
            else if (verboseOutput)
            {
                Console.WriteLine($"> skipping {item}");
            }
        }
    }

    /// <summary>Copies the given files (under <paramref name="source"/>) to the same relative paths under <paramref name="destination"/>.</summary>
    private static void CopyFiles(string source, string destination, IReadOnlyList<string> files)
    {
        Console.WriteLine($"### Copying below files from {source} to {destination}:");
        Console.WriteLine();
        Console.WriteLine(string.Join(Environment.NewLine, files));
        foreach (string file in files)
        {
            string destinationFile = file.Replace(source, destination, StringComparison.Ordinal);
            Directory.CreateDirectory(Path.GetDirectoryName(destinationFile)!);
            try
            {
                File.Copy(file, destinationFile, overwrite: true);
            }
            catch (UnauthorizedAccessException e)
            {
                Console.WriteLine($"Ignoring PermissionError: {e.Message}");
            }
        }
    }

    /// <summary>Runs a command, printing it and then its output; the exit code is not checked.</summary>
    private static int RunCommand(IReadOnlyList<string> command, string? workingDirectory = null)
    {
        Console.WriteLine("Running: " + string.Join(" ", command));
        ProcessStartInfo startInfo = new(command[0])
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = workingDirectory ?? "",
        };
        foreach (string argument in command.Skip(1))
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(startInfo)!;
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        foreach (string output in new[] { stdoutTask.Result, stderrTask.Result })
        {
            if (output.Length != 0)
            {
                Console.WriteLine(output);
            }
        }

        return process.ExitCode;
    }

    /// <summary>Prints the ##vso command that sets an Azure DevOps pipeline variable.</summary>
    private static void SetPipelineVariable(string name, string value)
    {
        Console.WriteLine($"{name} -> {value}");
        Console.WriteLine($"##vso[task.setvariable variable={name}]{value}");
    }
}
