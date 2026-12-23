// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Uploads, downloads, and lists the JITs of the JIT rolling build in SuperPMI Azure storage.

#:package System.CommandLine@$(SystemCommandLineVersion)
#:property Configuration=Release
#:property TargetFramework=$(BundledNETCoreAppTargetFramework)
#:property PublishAot=false

using System.CommandLine;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

var archOption = new Option<string?>("-arch") { Description = "Architecture (x64, x86, arm, arm64). Default: current architecture." };
var buildTypeOption = new Option<string>("-build_type") { Description = "Build type (Debug, Checked, Release). Default: Checked.", DefaultValueFactory = _ => "Checked" };
var hostOsOption = new Option<string?>("-host_os") { Description = "OS (windows, osx, linux). Default: current OS." };
var spmiLocationOption = new Option<string?>("-spmi_location")
{
    Description = "Directory in which to put SuperPMI files, such as downloaded MCH files, asm diffs, and repro .MC files. " +
                  "Optional. Default is 'spmi' within the repo 'artifacts' directory. " +
                  "If 'SUPERPMI_CACHE_DIRECTORY' environment variable is set to a path, it will use that directory.",
};
var skipCleanupOption = new Option<bool>("--skip_cleanup") { Description = "Skip intermediate file removal." };

var uploadGitHashOption = new Option<string>("-git_hash") { Description = "git hash", Required = true };
var useLatestJitChangeOption = new Option<bool>("--use_latest_jit_change")
{
    Description = "Starting with the given git hash, look backwards in the git log for the first change that includes any JIT " +
                  "change. We want to ensure that any git hash uploaded to the JIT rolling build store is a JIT change. This " +
                  "addresses a problem where Azure DevOps sometimes builds changes that come soon after a JIT change, instead of " +
                  "the JIT change itself.",
};
var uploadCommand = new Command("upload", "Upload clrjit to SuperPMI Azure storage.")
{
    archOption, buildTypeOption, hostOsOption, spmiLocationOption, uploadGitHashOption, useLatestJitChangeOption, skipCleanupOption,
};
uploadCommand.SetAction(async (result, cancellationToken) =>
{
    var settings = Settings.Create(result.GetValue(archOption), result.GetValue(buildTypeOption)!, result.GetValue(hostOsOption), result.GetValue(spmiLocationOption));
    if (!Directory.Exists(settings.ProductLocation))
    {
        Log.Error("Built product location could not be determined");
        return 1;
    }

    return await RollingBuild.UploadAsync(settings, result.GetValue(uploadGitHashOption)!, result.GetValue(useLatestJitChangeOption), cancellationToken);
});

var gitHashOption = new Option<string?>("-git_hash") { Description = "git hash" };
var targetDirOption = new Option<string?>("-target_dir") { Description = "Directory to put the downloaded JIT." };
var downloadCommand = new Command("download",
    "Download clrjit from SuperPMI Azure storage. If -git_hash is given, download exactly that JIT. If -git_hash is not given, " +
    "find the latest git hash from the main branch that corresponds to the current tree, and download that JIT. That is, find " +
    "an appropriate \"baseline\" JIT for doing asm diffs.")
{
    archOption, buildTypeOption, hostOsOption, spmiLocationOption, gitHashOption, targetDirOption, skipCleanupOption,
};
downloadCommand.SetAction(async (result, cancellationToken) =>
{
    var settings = Settings.Create(result.GetValue(archOption), result.GetValue(buildTypeOption)!, result.GetValue(hostOsOption), result.GetValue(spmiLocationOption));
    string? targetDir = result.GetValue(targetDirOption);
    if (targetDir is not null && !Directory.Exists(targetDir))
    {
        Log.Error("--target_dir directory does not exist");
        return 1;
    }

    string gitHash = result.GetValue(gitHashOption) ?? await RollingBuild.FindBaselineGitHashAsync(settings, returnFirstHash: false, cancellationToken);
    return await RollingBuild.DownloadAsync(settings, gitHash, targetDir, cancellationToken);
});

var allOption = new Option<bool>("--all") { Description = "Show all JITs, not just those for the specified (or default) OS, architecture, and flavor" };
var globalAllOption = new Option<bool>("--global_all") { Description = "Show all JITs in Azure Storage" };
var listCommand = new Command("list", "List clrjit in SuperPMI Azure storage.")
{
    archOption, buildTypeOption, hostOsOption, spmiLocationOption, gitHashOption, allOption, globalAllOption,
};
listCommand.SetAction(async (result, cancellationToken) =>
{
    var settings = Settings.Create(result.GetValue(archOption), result.GetValue(buildTypeOption)!, result.GetValue(hostOsOption), result.GetValue(spmiLocationOption));
    string? gitHash = result.GetValue(gitHashOption);
    bool all = result.GetValue(allOption), globalAll = result.GetValue(globalAllOption);
    if (all && globalAll)
    {
        Console.WriteLine("Only one of --all or --global_all can be specfied");
        return 1;
    }

    if (globalAll && gitHash is not null)
    {
        Console.WriteLine("If --global_all is specified, do not specify -git_hash");
        return 1;
    }

    if (!globalAll && gitHash is null)
    {
        gitHash = await RollingBuild.FindBaselineGitHashAsync(settings, returnFirstHash: true, cancellationToken);
    }

    return await RollingBuild.ListAsync(settings, gitHash, all, globalAll, cancellationToken);
});

var rootCommand = new RootCommand("Script to upload and manage rolling build clrjit");
rootCommand.Subcommands.Add(uploadCommand);
rootCommand.Subcommands.Add(downloadCommand);
rootCommand.Subcommands.Add(listCommand);
try
{
    return await rootCommand.Parse(args).InvokeAsync();
}
catch (RollingBuildException e)
{
    Log.Error(e.Message);
    return 1;
}

sealed class RollingBuildException(string message) : Exception(message);

sealed record Settings(string Arch, string BuildType, string HostOs, string RepoRoot, string ProductLocation, string SpmiLocation)
{
    private static readonly string[] s_validArches = ["x64", "x86", "arm", "arm64", "loongarch64", "riscv64", "wasm"];
    private static readonly string[] s_validBuildTypes = ["Debug", "Checked", "Release"];
    private static readonly string[] s_validHostOses = ["windows", "osx", "linux", "illumos", "solaris", "haiku", "freebsd", "browser", "android", "wasi"];

    public static Settings Create(string? arch, string buildType, string? hostOs, string? spmiLocation)
    {
        arch ??= RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.X86 => "x86",
            Architecture.Arm => "arm",
            Architecture.Arm64 => "arm64",
            var other => throw new RollingBuildException($"Unknown architecture: {other}"),
        };
        if (!s_validArches.Contains(arch))
        {
            throw new RollingBuildException($"Unknown arch {arch}.\nSupported architectures: {string.Join(", ", s_validArches)}");
        }

        buildType = buildType.Length == 0 ? buildType : char.ToUpperInvariant(buildType[0]) + buildType[1..].ToLowerInvariant();
        if (!s_validBuildTypes.Contains(buildType))
        {
            throw new RollingBuildException($"Unknown build_type {buildType}.\nSupported build types: {string.Join(", ", s_validBuildTypes)}");
        }

        hostOs ??= OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "osx" : OperatingSystem.IsLinux() ? "linux"
            : OperatingSystem.IsFreeBSD() ? "freebsd" : throw new RollingBuildException($"Unknown OS: {RuntimeInformation.OSDescription}");
        if (!s_validHostOses.Contains(hostOs))
        {
            throw new RollingBuildException($"Unknown host_os {hostOs}\nSupported OS: {string.Join(", ", s_validHostOses)}");
        }

        string repoRoot = Path.GetFullPath(Path.Combine(ScriptDirectory(), "..", "..", ".."));
        string artifacts = Path.Combine(repoRoot, "artifacts");
        string productLocation = Path.Combine(artifacts, "bin", "coreclr", $"{hostOs}.{arch}.{buildType}");
        spmiLocation = Path.GetFullPath(spmiLocation ?? Environment.GetEnvironmentVariable("SUPERPMI_CACHE_DIRECTORY") ?? Path.Combine(artifacts, "spmi"));
        return new Settings(arch, buildType, hostOs, repoRoot, productLocation, spmiLocation);
    }

    private static string ScriptDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}

static class RollingBuild
{
    private const string ContainerUri = "https://clrjit2.blob.core.windows.net/jitrollingbuild";
    private const string BuildsRootFolder = "builds";

    private static readonly HttpClient s_httpClient = new() { Timeout = TimeSpan.FromMinutes(30) };

    // Finds a JIT to use: the first change starting with the merge-base of HEAD and the newest */main branch that
    // includes any JIT changes (the rolling build only builds these) and has a JIT in the rolling build store. With
    // returnFirstHash, the first such change is returned without checking the store (used by list).
    public static async Task<string> FindBaselineGitHashAsync(Settings settings, bool returnFirstHash, CancellationToken cancellationToken)
    {
        string currentHash = Git(settings, "Couldn't determine current git hash", "rev-parse", "HEAD").Trim();
        Log.Info($"Current hash: {currentHash}");

        string mainHash = Git(settings, "Couldn't determine newest 'main' git hash", "branch", "-r", "--sort=-committerdate", "-v", "--list", "*/main")
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[1];

        string baselineHash = Git(settings, "Couldn't determine baseline git hash", "merge-base", currentHash, mainHash).Trim();
        Log.Info($"Baseline hash: {baselineHash}");

        // Enumerate the last 20 changes, starting with the baseline, that included JIT and JIT-EE GUID changes.
        string[] changeListHashes = Git(settings, "Couldn't determine list of JIT changes starting with baseline hash",
            "log", "--pretty=format:%H", baselineHash, "-20", "--", "src/coreclr/jit/*", "src/coreclr/inc/jiteeversionguid.h")
            .Trim().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (changeListHashes.Length == 0)
        {
            throw new RollingBuildException("No JIT changes found starting with baseline hash");
        }

        for (int hashNumber = 1; hashNumber <= changeListHashes.Length; hashNumber++)
        {
            string gitHash = changeListHashes[hashNumber - 1];
            Log.Info($"try {hashNumber}: {gitHash}");
            if (returnFirstHash)
            {
                return gitHash;
            }

            List<string> urls = await GetJitUrlsAsync(settings, gitHash, findAll: false, findGlobalAll: false, cancellationToken);
            if (urls.Count > 1)
            {
                if (hashNumber > 1)
                {
                    Log.Warning("Warning: the baseline found is not built with the first git hash with JIT code changes; there may be extraneous diffs");
                }

                return gitHash;
            }
        }

        Log.Error("Error: no baseline JIT found");
        throw new RollingBuildException("No baseline JIT found");
    }

    public static async Task<int> UploadAsync(Settings settings, string gitHash, bool useLatestJitChange, CancellationToken cancellationToken)
    {
        Log.Info("JIT upload");

        // Upload the primary JIT and any cross-compilation JITs (e.g. clrjit_universal_arm64_x64.dll) next to it.
        // Debug info isn't uploaded: it would increase each roll from about 190MB to over 900MB. The directory
        // isn't searched recursively since the JIT is also copied to the "sharedFramework" subdirectory.
        string jitName = settings.HostOs switch
        {
            "windows" => "clrjit.dll",
            "osx" => "libclrjit.dylib",
            "linux" => "libclrjit.so",
            _ => throw new RollingBuildException("Unknown host OS."),
        };
        string extension = Path.GetExtension(jitName);
        string jitPath = Path.Combine(settings.ProductLocation, jitName);
        if (!File.Exists(jitPath))
        {
            Log.Error($"Error: Couldn't find JIT at {jitPath}");
            throw new RollingBuildException("Missing JIT");
        }

        List<string> files = [jitPath];
        files.AddRange(Directory.EnumerateFiles(settings.ProductLocation)
            .Where(path => Path.GetFileName(path) is var name && name.Contains("clrjit", StringComparison.Ordinal) && name != jitName && name.EndsWith(extension, StringComparison.Ordinal)));

        string jitGitHash = gitHash;
        if (useLatestJitChange)
        {
            // Enumerate the last change, starting with the jit_git_hash, that included JIT and JIT-EE GUID changes.
            string[] command = ["log", "--pretty=format:%H", jitGitHash, "-1", "--", "src/coreclr/jit/*", "src/coreclr/inc/jiteeversionguid.h"];
            Log.Info($"Invoking: git {string.Join(" ", command)}");
            (int exitCode, string stdout) = RunGit(settings, command);
            string[] changeListHashes = exitCode == 0 ? stdout.Trim().Split('\n', StringSplitOptions.RemoveEmptyEntries) : [];
            if (changeListHashes.Length == 0)
            {
                Log.Warning("Couldn't find any JIT changes! Just using the argument git_hash");
            }
            else
            {
                jitGitHash = changeListHashes[0].Trim();
                Log.Info($"Using git_hash {jitGitHash}");
            }
        }

        Log.Info("Uploading:");
        foreach (string file in files)
        {
            Log.Info($"  {file}");
        }

        string token = GetStorageAccessToken();
        string blobFolderName = $"{BuildsRootFolder}/{jitGitHash}/{settings.HostOs}/{settings.Arch}/{settings.BuildType}";
        long totalBytesUploaded = 0;
        foreach (string file in files)
        {
            totalBytesUploaded += new FileInfo(file).Length;
            string blobUri = $"{ContainerUri}/{blobFolderName}/{Path.GetFileName(file)}";
            Log.Info($"Uploading: {file} -> {blobUri}");
            await UploadBlobAsync(blobUri, file, token, cancellationToken);
        }

        Log.Info($"Uploaded {totalBytesUploaded} bytes");
        Log.Info("Finished JIT upload");
        return 0;
    }

    public static async Task<int> DownloadAsync(Settings settings, string gitHash, string? targetDir, CancellationToken cancellationToken)
    {
        List<string> urls = await GetJitUrlsAsync(settings, gitHash, findAll: false, findGlobalAll: false, cancellationToken);
        if (urls.Count == 0)
        {
            Log.Warning("Nothing to download");
            return 0;
        }

        // Use the same default download location for the JIT as superpmi-driver uses for downloading a baseline JIT.
        targetDir = Path.GetFullPath(targetDir ?? Path.Combine(settings.SpmiLocation, "basejit", $"{gitHash}.{settings.HostOs}.{settings.Arch}.{settings.BuildType}"));
        Directory.CreateDirectory(targetDir);

        Log.Info("Downloading:");
        foreach (string url in urls)
        {
            Log.Info($"  {url}");
        }

        foreach (string url in urls)
        {
            await DownloadFileAsync(url, Path.Combine(targetDir, url.Split('/')[^1]), cancellationToken);
        }

        return 0;
    }

    public static async Task<int> ListAsync(Settings settings, string? gitHash, bool all, bool globalAll, CancellationToken cancellationToken)
    {
        List<string> urls = await GetJitUrlsAsync(settings, gitHash, all, globalAll, cancellationToken);
        Log.Info(globalAll ? $"{urls.Count} JIT files" : $"{urls.Count} JIT files for {BlobFilter(settings, gitHash, all)}");
        Log.Info("");
        foreach (string url in urls)
        {
            Log.Info(url);
        }

        return 0;
    }

    private static string BlobFilter(Settings settings, string? gitHash, bool findAll) =>
        findAll ? $"{gitHash}/" : $"{gitHash}/{settings.HostOs}/{settings.Arch}/{settings.BuildType}";

    // The URLs of the JITs for the git hash and the OS/architecture/build type (or all of them for the git hash
    // with findAll, or everything in the store with findGlobalAll). The URLs look like:
    //   https://clrjit2.blob.core.windows.net/jitrollingbuild/builds/<git_hash>/linux/x64/Checked/libclrjit.so
    private static async Task<List<string>> GetJitUrlsAsync(Settings settings, string? gitHash, bool findAll, bool findGlobalAll, CancellationToken cancellationToken)
    {
        string blobFilter = BlobFilter(settings, gitHash, findAll);
        string prefixFilter = $"{ContainerUri}/{BuildsRootFolder}/{blobFilter}".ToLowerInvariant();
        return await ListBlobsAsync(
            url => findGlobalAll || url.StartsWith(prefixFilter, StringComparison.OrdinalIgnoreCase),
            findGlobalAll ? null : blobFilter,
            cancellationToken);
    }

    // Lists the blobs with the container REST API, which needs no authentication. A query returns at most 5000 results;
    // the XML of a partial result contains a <NextMarker> element to pass as "marker" to get the next ones.
    private static async Task<List<string>> ListBlobsAsync(Func<string, bool> filter, string? prefix, CancellationToken cancellationToken)
    {
        var urls = new List<string>();
        string listUriRoot = $"{ContainerUri}?restype=container&comp=list&prefix={BuildsRootFolder}/{prefix}";
        string marker = "";
        while (true)
        {
            string listUri = listUriRoot + marker;
            string contents;
            try
            {
                contents = await s_httpClient.GetStringAsync(listUri, cancellationToken);
            }
            catch (HttpRequestException e)
            {
                Log.Error($"Didn't find any collections using {listUri}");
                Log.Error($"  Error: {e.Message}");
                throw new RollingBuildException("Failed to list JITs");
            }

            foreach (string item in contents.Split("<Url>").Skip(1))
            {
                string url = item.Split("</Url>")[0].Trim();
                if (filter(url))
                {
                    urls.Add(url);
                }
            }

            Match match = Regex.Match(contents, "^.*<NextMarker>(.*)</NextMarker>.*");
            if (!match.Success)
            {
                return urls;
            }

            marker = "&marker=" + match.Groups[1].Value;
        }
    }

    // Retries up to 5 times, except when the file is not found.
    private static async Task DownloadFileAsync(string uri, string targetPath, CancellationToken cancellationToken)
    {
        Log.Info($"Download: {uri} -> {targetPath}");
        const int NumTries = 5;
        for (int tryNumber = 1; ; tryNumber++)
        {
            try
            {
                using HttpResponseMessage response = await s_httpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    Log.Error("HTTP 404 error");
                }

                response.EnsureSuccessStatusCode();
                await using var file = File.Create(targetPath);
                await response.Content.CopyToAsync(file, cancellationToken);
                return;
            }
            catch (HttpRequestException e) when (tryNumber < NumTries && e.StatusCode != HttpStatusCode.NotFound)
            {
                Log.Error($"Try {tryNumber}/{NumTries} got error: {e.Message}");
                int sleepSeconds = tryNumber * 2;
                Log.Info($"Sleeping for {sleepSeconds} seconds before next try");
                await Task.Delay(TimeSpan.FromSeconds(sleepSeconds), cancellationToken);
            }
        }
    }

    // Uploads with the Azure CLI's credentials (the upload runs in an AzureCLI task), replacing an existing blob.
    private static async Task UploadBlobAsync(string blobUri, string file, string token, CancellationToken cancellationToken)
    {
        HttpRequestMessage CreateRequest(HttpMethod method)
        {
            var request = new HttpRequestMessage(method, blobUri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add("x-ms-version", "2021-08-06");
            return request;
        }

        using (HttpRequestMessage head = CreateRequest(HttpMethod.Head))
        using (HttpResponseMessage response = await s_httpClient.SendAsync(head, cancellationToken))
        {
            if (response.IsSuccessStatusCode)
            {
                Log.Warning("Warning: replacing existing blob!");
                using HttpRequestMessage delete = CreateRequest(HttpMethod.Delete);
                using HttpResponseMessage deleteResponse = await s_httpClient.SendAsync(delete, cancellationToken);
                deleteResponse.EnsureSuccessStatusCode();
            }
        }

        await using FileStream stream = File.OpenRead(file);
        using HttpRequestMessage put = CreateRequest(HttpMethod.Put);
        put.Headers.Add("x-ms-blob-type", "BlockBlob");
        put.Content = new StreamContent(stream);
        put.Content.Headers.ContentLength = stream.Length;
        using HttpResponseMessage putResponse = await s_httpClient.SendAsync(put, cancellationToken);
        if (!putResponse.IsSuccessStatusCode)
        {
            throw new RollingBuildException($"Upload of {blobUri} failed: {(int)putResponse.StatusCode} {putResponse.ReasonPhrase}\n{await putResponse.Content.ReadAsStringAsync(cancellationToken)}");
        }
    }

    private static string GetStorageAccessToken()
    {
        string[] command = ["az", "account", "get-access-token", "--resource", "https://storage.azure.com/", "--query", "accessToken", "--output", "tsv"];
        var startInfo = OperatingSystem.IsWindows() ? new ProcessStartInfo("cmd.exe", ["/c", .. command]) : new ProcessStartInfo(command[0], command[1..]);
        startInfo.RedirectStandardOutput = true;
        using Process process = Process.Start(startInfo)!;
        string token = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        if (process.ExitCode != 0 || token.Length == 0)
        {
            throw new RollingBuildException("Couldn't get an Azure Storage access token with the Azure CLI ('az login' first).");
        }

        return token;
    }

    private static string Git(Settings settings, string error, params string[] arguments)
    {
        (int exitCode, string stdout) = RunGit(settings, arguments);
        return exitCode == 0 ? stdout : throw new RollingBuildException(error);
    }

    private static (int ExitCode, string Stdout) RunGit(Settings settings, string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git", arguments) { WorkingDirectory = settings.RepoRoot, RedirectStandardOutput = true };
        using Process process = Process.Start(startInfo)!;
        string stdout = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, stdout);
    }
}

static class Log
{
    public static void Info(string message) => Write(message);
    public static void Warning(string message) => Write(message);
    public static void Error(string message) => Write(message);

    private static void Write(string message) => Console.Error.WriteLine($"[{DateTime.Now:HH:mm:ss}] {message}");
}
