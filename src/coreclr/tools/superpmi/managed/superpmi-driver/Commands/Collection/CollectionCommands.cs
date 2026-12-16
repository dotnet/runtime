// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SuperPmi.Driver;

internal static partial class SpmiCommands
{
    static partial void AddCollectionCommands(List<Command> commands)
    {
        commands.Add(CollectBenchmarks.CreateCommand());
        commands.Add(CollectAspNet.CreateCommand());
        commands.Add(CollectAspNet2.CreateCommand());
        commands.Add(CollectNativeAotApp.CreateCommand());
    }
}

/// <summary>Shared pieces of the collection work items.</summary>
internal static partial class CollectionUtil
{
    private static readonly HttpClient s_httpClient = CreateHttpClient();

    /// <summary>
    /// Runs a command with the console inherited and returns its exit code (subprocess.run). Throws an
    /// <see cref="SpmiException"/> if it can't be started. <paramref name="environment"/> entries are added to the
    /// inherited environment.
    /// </summary>
    public static int RunInherited(IReadOnlyList<string> command, string? workingDirectory = null, IReadOnlyDictionary<string, string>? environment = null)
    {
        ProcessStartInfo startInfo = new(command[0], command.Skip(1))
        {
            UseShellExecute = false,
            WorkingDirectory = workingDirectory ?? "",
        };
        if (environment is not null)
        {
            foreach ((string name, string value) in environment)
            {
                startInfo.Environment[name] = value;
            }
        }

        Process process;
        try
        {
            process = Process.Start(startInfo)!;
        }
        catch (Win32Exception e)
        {
            throw new SpmiException($"{e.Message}: '{command[0]}'");
        }

        using (process)
        {
            process.WaitForExit();
            return process.ExitCode;
        }
    }

    /// <summary>"clrjit" -> "clrjit.dll" on Windows, "libclrjit.dylib" on macOS, "libclrjit.so" elsewhere.</summary>
    public static string NativeDll(string name) =>
        OperatingSystem.IsWindows() ? $"{name}.dll" : OperatingSystem.IsMacOS() ? $"lib{name}.dylib" : $"lib{name}.so";

    /// <summary>"ilc" -> "ilc.exe" on Windows.</summary>
    public static string NativeExe(string name) => OperatingSystem.IsWindows() ? $"{name}.exe" : name;

    /// <summary>The absolute path, with a leading "~" expanded to the home directory (Path.expanduser().resolve()).</summary>
    public static string FullPath(string path)
    {
        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal))
        {
            path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path[1..];
        }

        return Path.GetFullPath(path);
    }

    /// <summary>The absolute path with all symbolic links resolved (os.path.realpath).</summary>
    public static string RealPath(string path)
    {
        string fullPath = Path.GetFullPath(path);
        string root = Path.GetPathRoot(fullPath) ?? "";
        string current = root;
        foreach (string part in fullPath[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (info.LinkTarget is not null && info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
            {
                current = target.FullName;
            }
        }

        return current;
    }

    /// <summary>The executable on the PATH (shutil.which), or null.</summary>
    public static string? Which(string name)
    {
        string[] extensions = OperatingSystem.IsWindows() && !Path.HasExtension(name)
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD").Split(';', StringSplitOptions.RemoveEmptyEntries)
            : [""];
        return (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(directory => extensions.Select(extension => Path.Combine(directory, name + extension)))
            .FirstOrDefault(File.Exists);
    }

    /// <summary>The MinGit assets of the latest Git for Windows release, as (name, download URL).</summary>
    public static List<(string Name, string Url)> GetMinGitAssets()
    {
        using JsonDocument release = JsonDocument.Parse(DownloadString("https://api.github.com/repos/git-for-windows/git/releases/latest"));
        return [.. release.RootElement.GetProperty("assets").EnumerateArray()
            .Select(asset => (Name: asset.GetProperty("name").GetString() ?? "", Url: asset.GetProperty("browser_download_url").GetString() ?? ""))];
    }

    /// <summary>
    /// Downloads a MinGit asset, unpacks it into <c>&lt;tools_dir&gt;/git</c> and puts its <c>cmd</c> directory on the PATH.
    /// </summary>
    public static void InstallMinGit((string Name, string Url) asset, string toolsDirectory)
    {
        Directory.CreateDirectory(toolsDirectory);
        string zipPath = Path.Combine(toolsDirectory, asset.Name);
        DownloadFile(asset.Url, zipPath);
        string gitDirectory = Path.Combine(toolsDirectory, "git");
        DeleteDirectoryIgnoringErrors(gitDirectory);
        ZipFile.ExtractToDirectory(zipPath, gitDirectory);
        File.Delete(zipPath);
        FileUtil.PrependToPath(Path.Combine(gitDirectory, "cmd"));
    }

    /// <summary>MinGit asset names: <c>MinGit-&lt;version&gt;-{32-bit|64-bit|arm64}.zip</c>.</summary>
    [GeneratedRegex(@"^MinGit-.*-(32-bit|64-bit|arm64)\.zip$", RegexOptions.IgnoreCase)]
    public static partial Regex MinGitAssetRegex();

    /// <summary>Deletes a directory tree, ignoring errors (shutil.rmtree(ignore_errors=True)); read-only files are deleted too.</summary>
    public static void DeleteDirectoryIgnoringErrors(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        try
        {
            foreach (string file in Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }

        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The files matching the pattern directly in (or anywhere under) the directory, with Python glob matching semantics.</summary>
    public static IEnumerable<string> Glob(string directory, string pattern, bool recursive = false) =>
        Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, pattern, new EnumerationOptions
            {
                MatchType = MatchType.Simple,
                MatchCasing = MatchCasing.PlatformDefault,
                RecurseSubdirectories = recursive,
                IgnoreInaccessible = true,
                AttributesToSkip = 0,
            })
            : [];

    public static string DownloadString(string url) =>
        s_httpClient.GetStringAsync(url).GetAwaiter().GetResult();

    public static void DownloadFile(string url, string destination)
    {
        using HttpResponseMessage response = s_httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
        response.EnsureSuccessStatusCode();
        using Stream source = response.Content.ReadAsStream();
        using FileStream target = File.Create(destination);
        source.CopyTo(target);
    }

    /// <summary>The architecture of the machine, in the naming used by the runtime repo.</summary>
    public static string HostArch() => RuntimeInformation.OSArchitecture switch
    {
        Architecture.X64 => "x64",
        Architecture.Arm64 => "arm64",
        Architecture.X86 => "x86",
        Architecture.Arm or Architecture.Armv6 => "arm",
        var other => other.ToString().ToLowerInvariant(),
    };

    private static HttpClient CreateHttpClient()
    {
        HttpClient client = new() { Timeout = TimeSpan.FromMinutes(30) };

        // The GitHub API rejects requests without a User-Agent.
        client.DefaultRequestHeaders.UserAgent.ParseAdd("superpmi-driver");
        return client;
    }
}
