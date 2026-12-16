// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SuperPmi.Driver;

/// <summary>Finding (or downloading) the tools, JITs and data the superpmi commands use.</summary>
internal static partial class SuperPmiTools
{
    // Besides the collections, the superpmi container holds a fallback copy of pmi.dll, coredistools and the pintools
    // used for throughput measurements; another container holds the JIT rolling builds used as baseline JITs.
    public const string AzPintoolsRootFolder = "pintools";
    public const string PintoolsCurrentVersion = "1.0";
    public const string AzJitRollingBuildContainerName = "jitrollingbuild";
    public const string AzBuildsRootFolder = "builds";
    public const string AzBlobStorageJitRollingBuildContainerUri = SpmiStorage.AccountUri + AzJitRollingBuildContainerName;

    /// <summary>Finds a tool (or any file, e.g. the JIT) in Core_Root, then the product directory, then on the PATH.</summary>
    public static string? FindTool(SuperPmiSettings s, string toolName, bool searchCoreRoot = true, bool searchProductLocation = true, bool searchPath = true, bool throwOnNotFound = true)
    {
        if (searchCoreRoot && s.CoreRoot is not null && Directory.Exists(s.CoreRoot))
        {
            string toolPath = Path.Combine(s.CoreRoot, toolName);
            if (File.Exists(toolPath))
            {
                Log.Debug($"Using {toolName} from Core_Root: {toolPath}");
                return toolPath;
            }
        }

        // superpmi and mcs don't depend on managed code libraries, so they can be used directly from the product directory.
        if (searchProductLocation && s.ProductLocation.Length != 0 && Directory.Exists(s.ProductLocation))
        {
            string toolPath = Path.Combine(s.ProductLocation, toolName);
            if (File.Exists(toolPath))
            {
                Log.Debug($"Using {toolName} from product build location: {toolPath}");
                return toolPath;
            }
        }

        if (searchPath && FileUtil.FindOnPath(toolName) is string pathToolPath)
        {
            Log.Debug($"Using {toolName} from PATH: {pathToolPath}");
            return pathToolPath;
        }

        if (throwOnNotFound)
        {
            throw new SpmiException("Tool " + toolName + " not found. Have you built the runtime repo and created a Core_Root, or put it on your PATH?");
        }

        return null;
    }

    /// <summary>The -jit_name, or the JIT file name for the host and target.</summary>
    public static string GetJitName(SuperPmiSettings s) =>
        s.JitName ?? Assemblies.DetermineJitName(s.HostOs, s.TargetOs.Length == 0 ? null : s.TargetOs, s.Arch, s.TargetArch.Length == 0 ? s.Arch : s.TargetArch);

    private static string ExeName(SuperPmiSettings s, string name, string unsupported) => s.HostOs switch
    {
        "osx" or "linux" => name,
        "windows" => name + ".exe",
        _ => throw new SpmiException(unsupported),
    };

    public static string DetermineSuperPmiToolPath(SuperPmiSettings s) => FindTool(s, ExeName(s, "superpmi", "Unknown OS."))!;

    public static string DetermineMcsToolPath(SuperPmiSettings s) => FindTool(s, ExeName(s, "mcs", "Unsupported OS."))!;

    public static string DetermineDotnetToolName(SuperPmiSettings s) => ExeName(s, "dotnet", "Unsupported OS.");

    /// <summary>
    /// The JIT-EE version, used to pick the MCH files: the GUID in the JITEEVersionIdentifier comment of
    /// src/coreclr/inc/jiteeversionguid.h, else "mcs -printJITEEVersion", else "unknown-jit-ee-version".
    /// </summary>
    public static string DetermineJitEeVersion(SuperPmiSettings s)
    {
        string jiteeversionguidPath = Path.Combine(s.CoreclrDir, "inc", "jiteeversionguid.h");
        if (File.Exists(jiteeversionguidPath))
        {
            foreach (string line in File.ReadLines(jiteeversionguidPath))
            {
                Match match = JitEEVersionPattern().Match(line);
                if (match.Success)
                {
                    string version = match.Groups[1].Value.ToLowerInvariant();
                    Log.Info($"Using JIT/EE Version from jiteeversionguid.h: {version}");
                    return version;
                }
            }

            Log.Warning($"Warning: couldn't find JITEEVersionIdentifier in {jiteeversionguidPath}; is the file corrupt?");
        }

        string mcsPath = DetermineMcsToolPath(s);
        (int exitCode, string stdout) = ProcessRunner.RunForStdout([mcsPath, "-printJITEEVersion"]);
        if (exitCode == 0)
        {
            string version = stdout.Trim().ToLowerInvariant();
            Log.Info($"Using JIT/EE Version from mcs: {version}");
            return version;
        }

        const string DefaultJitEeVersion = "unknown-jit-ee-version";
        Log.Info($"Using default JIT/EE Version: {DefaultJitEeVersion}");
        return DefaultJitEeVersion;
    }

    /// <summary>
    /// The coredistools library: in Core_Root, else in Core_Root/R2RDump (copied to Core_Root), else downloaded
    /// from the cached copy in Azure Storage into Core_Root (which is created if needed).
    /// </summary>
    public static string DetermineCoredisTools(SuperPmiSettings s)
    {
        if (s.CoreRoot is null)
        {
            throw new SpmiException("Core_Root not set properly");
        }

        string coredistoolsDllName = s.HostOs.ToLowerInvariant() switch
        {
            "osx" => "libcoredistools.dylib",
            "linux" => "libcoredistools.so",
            "windows" => "coredistools.dll",
            _ => throw new SpmiException($"Unknown host os: {s.HostOs}"),
        };

        string coredistoolsLocation = Path.Combine(s.CoreRoot, coredistoolsDllName);
        if (File.Exists(coredistoolsLocation))
        {
            Log.Info($"Using coredistools found at {coredistoolsLocation}");
        }
        else
        {
            string r2rDumpLocation = Path.Combine(s.CoreRoot, "R2RDump", coredistoolsDllName);
            if (File.Exists(r2rDumpLocation))
            {
                Log.Info($"Using coredistools found at {r2rDumpLocation} (copying to {coredistoolsLocation})");
                Log.Debug($"Copying {r2rDumpLocation} -> {coredistoolsLocation}");
                File.Copy(r2rDumpLocation, coredistoolsLocation, overwrite: true);
            }
            else
            {
                // Replay and asm diffs run superpmi from Core_Root, so it has to exist even after a product-only build.
                if (!Directory.Exists(s.CoreRoot))
                {
                    Log.Warning($"Warning: Core_Root does not exist at \"{s.CoreRoot}\"; creating it now");
                    Directory.CreateDirectory(s.CoreRoot);
                }

                string uri = $"{SpmiStorage.SuperPmiContainerUri}/libcoredistools/{s.HostOs.ToLowerInvariant()}-{s.Arch.ToLowerInvariant()}/{coredistoolsDllName}";
                Download.DownloadOneUrl(uri, coredistoolsLocation, isAzureStorage: true, displayProgress: !s.NoProgress);
            }
        }

        if (!File.Exists(coredistoolsLocation))
        {
            throw new SpmiException("Unable to find coredistools.");
        }

        return coredistoolsLocation;
    }

    /// <summary>pmi.dll: -pmi_location, else on the PATH, else in Core_Root, else downloaded from Azure Storage into Core_Root.</summary>
    public static string DeterminePmiLocation(SuperPmiSettings s)
    {
        string pmiLocation;
        if (s.PmiLocation is not null)
        {
            pmiLocation = Path.GetFullPath(s.PmiLocation);
            if (!File.Exists(pmiLocation))
            {
                throw new SpmiException($"PMI not found at {pmiLocation}");
            }

            Log.Info($"Using PMI at {pmiLocation}");
        }
        else if (FileUtil.FindOnPath("pmi.dll") is string pathPmiLocation)
        {
            pmiLocation = pathPmiLocation;
            Log.Info($"Using PMI found on PATH at {pmiLocation}");
        }
        else
        {
            pmiLocation = Path.Combine(s.CoreRoot!, "pmi.dll");
            if (File.Exists(pmiLocation))
            {
                Log.Info($"Using PMI found at {pmiLocation}");
            }
            else
            {
                Download.DownloadOneUrl(SpmiStorage.SuperPmiContainerUri + "/pmi/pmi.dll", pmiLocation, isAzureStorage: true, displayProgress: !s.NoProgress);
            }
        }

        if (!File.Exists(pmiLocation))
        {
            throw new SpmiException($"PMI not found at {pmiLocation}");
        }

        return pmiLocation;
    }

    /// <summary>Logs how to set an environment variable on the host ("set" or "export").</summary>
    public static void LogEnvironmentVariable(LogLevel level, SuperPmiSettings s, string name, string value) =>
        Log.Write(level, s.HostOs == "windows" ? $"set {name}={value}" : $"export {name}={value}");

    /// <summary>
    /// Validates -base_jit_path, or finds a baseline JIT: the merge-base of the current hash (or -git_hash) with the
    /// newest */main branch (or -base_git_hash exactly), then the newest of the last 20 JIT changes from there that
    /// is in the local basejit cache or in the JIT rolling build storage (downloaded into the cache).
    /// </summary>
    public static void ProcessBaseJitPathArg(SuperPmiSettings s)
    {
        if (s.BaseJitPath is not null)
        {
            if (!File.Exists(s.BaseJitPath))
            {
                throw new SpmiException("Specified -base_jit_path does not point to a file");
            }

            s.BaseJitPath = Path.GetFullPath(s.BaseJitPath);
            return;
        }

        string defaultBasejitRootDir = Path.Combine(s.SpmiLocation, "basejit");

        using (new ChangeDir(s.RuntimeRepoLocation))
        {
            string currentHash;
            if (s.GitHash is null)
            {
                (int exitCode, string stdout) = RunGit(["git", "rev-parse", "HEAD"]);
                if (exitCode != 0)
                {
                    throw new SpmiException("Couldn't determine current git hash");
                }

                currentHash = stdout.Trim();
                Log.Debug($"Current hash: {currentHash}");
            }
            else
            {
                currentHash = s.GitHash;
            }

            string baselineHash;
            if (s.BaseGitHash is null)
            {
                (int exitCode, string stdout) = RunGit(["git", "branch", "-r", "--sort=-committerdate", "-v", "--list", "*/main"]);
                if (exitCode != 0)
                {
                    throw new SpmiException("Couldn't determine newest 'main' git hash");
                }

                string[] fields = stdout.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length < 2)
                {
                    throw new SpmiException("Couldn't determine newest 'main' git hash");
                }

                (exitCode, stdout) = RunGit(["git", "merge-base", currentHash, fields[1]]);
                if (exitCode != 0)
                {
                    throw new SpmiException("Couldn't determine baseline git hash");
                }

                baselineHash = stdout.Trim();
                Log.Info($"Baseline hash: {baselineHash}");
            }
            else
            {
                baselineHash = s.BaseGitHash;
            }

            List<string> changeListHashes;
            if (s.BaseGitHash is null)
            {
                (int exitCode, string stdout) = RunGit(["git", "log", "--pretty=format:%H", baselineHash, "-20", "--", "src/coreclr/jit/*", "src/coreclr/inc/jiteeversionguid.h"]);
                if (exitCode != 0)
                {
                    throw new SpmiException("Couldn't determine list of JIT changes starting with baseline hash");
                }

                changeListHashes = Py.SplitLines(stdout.Trim());
                if (changeListHashes.Count == 0)
                {
                    throw new SpmiException("No JIT changes found starting with baseline hash");
                }
            }
            else
            {
                changeListHashes = [s.BaseGitHash];
            }

            int hashNumber = 1;
            foreach (string gitHash in changeListHashes)
            {
                Log.Debug($"{hashNumber}: {gitHash}");

                string jitName = GetJitName(s);
                string basejitDir = Path.Combine(defaultBasejitRootDir, $"{gitHash}.{s.HostOs}.{s.Arch}.{s.BuildType}");
                string basejitPath = Path.Combine(basejitDir, jitName);
                if (File.Exists(basejitPath))
                {
                    s.BaseJitPath = basejitPath;
                    Log.Info($"Using baseline {s.BaseJitPath}");
                    return;
                }

                string blobUri = $"{AzBlobStorageJitRollingBuildContainerUri}/{AzBuildsRootFolder}/{gitHash}/{s.HostOs}/{s.Arch}/{s.BuildType}/{jitName}";
                List<string> localFiles = Download.DownloadFiles([blobUri], basejitDir, verbose: false, failIfNotFound: false, isAzureStorage: true) ?? [];
                if (localFiles.Count > 0)
                {
                    if (hashNumber > 1)
                    {
                        Log.Warning("Warning: the baseline found is not built with the first git hash with JIT code changes; there may be extraneous diffs");
                    }

                    if (localFiles.Count > 1)
                    {
                        Log.Error("Error: downloaded more than one file?");
                    }

                    s.BaseJitPath = localFiles[0];
                    Log.Info($"Downloaded {blobUri}");
                    Log.Info($"Using baseline {s.BaseJitPath}");
                    return;
                }

                hashNumber++;
            }

            Log.Error("Error: no baseline JIT found");
        }

        throw new SpmiException("No baseline JIT found");
    }

    private static (int ExitCode, string Stdout) RunGit(IReadOnlyList<string> command)
    {
        Log.Debug("Invoking: " + string.Join(" ", command));
        return ProcessRunner.RunForStdout(command);
    }

    public static string GetPintoolsPath(SuperPmiSettings s) =>
        Path.Combine(s.SpmiLocation, "pintools", PintoolsCurrentVersion, s.HostOs.ToLowerInvariant());

    public static string GetPinExePath(SuperPmiSettings s) =>
        Path.Combine(GetPintoolsPath(s), s.HostOs.ToLowerInvariant() == "windows" ? "pin.exe" : "pin");

    public static string GetInscountPintoolPath(SuperPmiSettings s)
    {
        string pintoolFileName = s.HostOs.ToLowerInvariant() switch
        {
            "osx" => "libclrjit_inscount.dylib",
            "windows" => "clrjit_inscount.dll",
            _ => "libclrjit_inscount.so",
        };
        return Path.Combine(GetPintoolsPath(s), "clrjit_inscount_" + s.Arch, pintoolFileName);
    }

    /// <summary>Downloads the pintools package for measuring the JIT from Azure Storage, unless it's there already.</summary>
    public static void DownloadClrjitPintool(SuperPmiSettings s)
    {
        if (File.Exists(GetPinExePath(s)))
        {
            return;
        }

        string extension = s.HostOs.ToLowerInvariant() == "windows" ? "zip" : "tar.gz";
        string pintoolsRelPath = $"{AzPintoolsRootFolder}/{PintoolsCurrentVersion}/{s.HostOs.ToLowerInvariant()}.{extension}";
        string pintoolUri = $"{SpmiStorage.SuperPmiContainerUri}/{pintoolsRelPath}";
        List<string> localFiles = Download.DownloadFiles([pintoolUri], GetPintoolsPath(s), verbose: false, failIfNotFound: false, isAzureStorage: true) ?? [];
        if (localFiles.Count <= 0)
        {
            Log.Error($"Error: {pintoolsRelPath} not found");
            throw new SpmiException($"{pintoolsRelPath} not found");
        }
    }

    /// <summary>The compiler version and whether native PGO was used, from the JIT's build string ("RyuJIT built by ..."), or null.</summary>
    public static (string Version, bool WithNativePgo)? DecodeClrjitBuildString(string clrjitPath)
    {
        string contents = Encoding.Latin1.GetString(File.ReadAllBytes(clrjitPath));
        Match match = JitBuildStringPattern().Match(contents);
        if (!match.Success)
        {
            return null;
        }

        return (match.Groups[1].Value, match.Groups[4].Value.Contains("with native PGO", StringComparison.Ordinal));
    }

    /// <summary>The artifacts directory base name for an MCH file: its name without ".mch", prefixed by the -tag, if any.</summary>
    public static string CreateArtifactsBaseName(SuperPmiSettings s, string mchFile)
    {
        string baseName = Path.GetFileName(mchFile);
        if (baseName.EndsWith(".mch", StringComparison.OrdinalIgnoreCase))
        {
            baseName = baseName[..^4];
        }

        return s.Tag is null ? baseName : $"{s.Tag}.{baseName}";
    }

    public static bool HasExtension(string path, params string[] extensions) =>
        extensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"^constexpr GUID JITEEVersionIdentifier *= *{ */\* *([^ ]*) *\*/")]
    private static partial Regex JitEEVersionPattern();

    [GeneratedRegex(@"RyuJIT built by ([^\0]+?) targeting ([^\0]+?)-([^\0]+?)(| \(with native PGO\)| \(without native PGO\)|)\0")]
    private static partial Regex JitBuildStringPattern();
}
