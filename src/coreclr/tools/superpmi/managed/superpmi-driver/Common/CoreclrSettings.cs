// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace SuperPmi.Driver;

/// <summary>
/// The host OS, architecture, build type and the repo locations derived from them. Locations
/// default to the repo's artifacts layout; the repo is found above the driver's directory (it's published into
/// artifacts/bin/coreclr/&lt;os&gt;.&lt;arch&gt;.&lt;config&gt;), and outside a repo (e.g. on Helix) the defaults are
/// computed the same way but not expected to exist.
/// </summary>
internal sealed class CoreclrSettings
{
    public static readonly string[] ValidArches = ["x64", "x86", "arm", "arm64", "loongarch64", "riscv64", "wasm"];
    public static readonly string[] ValidBuildTypes = ["Debug", "Checked", "Release"];
    public static readonly string[] ValidHostOses = ["windows", "osx", "linux", "illumos", "solaris", "haiku", "freebsd", "browser", "android", "wasi"];

    private CoreclrSettings(string hostOs, string arch, string buildType, string repoRoot)
    {
        HostOs = hostOs;
        Arch = arch;
        BuildType = buildType;
        RuntimeRepoLocation = repoRoot;
        ArtifactsLocation = Path.Combine(repoRoot, "artifacts");
        CoreclrDir = Path.Combine(repoRoot, "src", "coreclr");
    }

    public string HostOs { get; }
    public string Arch { get; }
    public string BuildType { get; }
    public string RuntimeRepoLocation { get; }
    public string ArtifactsLocation { get; }
    public string CoreclrDir { get; }
    public string TestLocation { get; private set; } = "";
    public string? CoreRoot { get; private set; }
    public string ProductLocation { get; private set; } = "";

    /// <summary>The OS / architecture / config part of artifact directory names, e.g. "linux.x64.Checked".</summary>
    public string Configuration => $"{HostOs}.{Arch}.{BuildType}";

    /// <summary>
    /// Validates and defaults the common arguments. With a <c>require*</c> flag, the default location must exist;
    /// a location given on the command line is always used as is.
    /// </summary>
    public static CoreclrSettings Create(
        string? hostOs = null,
        string? arch = null,
        string? buildType = null,
        string? coreRoot = null,
        string defaultBuildType = "Debug",
        bool requireBuiltCoreRoot = false,
        bool requireBuiltProductDir = false,
        bool requireBuiltTestDir = false)
    {
        hostOs ??= DefaultHostOs();
        if (!ValidHostOses.Contains(hostOs))
        {
            throw new SpmiException($"Unknown host_os {hostOs}\nSupported OS: {string.Join(", ", ValidHostOses)}");
        }

        arch ??= DefaultArch();
        if (!ValidArches.Contains(arch))
        {
            throw new SpmiException($"Unknown arch {arch}.\nSupported architectures: {string.Join(", ", ValidArches)}");
        }

        buildType = buildType is null ? defaultBuildType : Capitalize(buildType);
        if (!ValidBuildTypes.Contains(buildType))
        {
            throw new SpmiException($"Unknown build_type {buildType}.\nSupported build types: {string.Join(", ", ValidBuildTypes)}");
        }

        CoreclrSettings settings = new(hostOs, arch, buildType, FindRepoRoot());

        string defaultTestLocation = Path.Combine(settings.ArtifactsLocation, "tests", "coreclr", settings.Configuration);
        if (!Directory.Exists(defaultTestLocation) && requireBuiltTestDir)
        {
            throw new SpmiException("Error, incorrect test location.");
        }

        settings.TestLocation = defaultTestLocation;

        if (coreRoot is not null)
        {
            if (!Directory.Exists(coreRoot) && requireBuiltCoreRoot)
            {
                throw new SpmiException("Error, Core_Root could not be determined, or points to a location that doesn't exist.");
            }

            settings.CoreRoot = coreRoot;
        }
        else
        {
            string defaultCoreRoot = Path.Combine(settings.TestLocation, "Tests", "Core_Root");
            if (!Directory.Exists(defaultCoreRoot) && requireBuiltCoreRoot)
            {
                throw new SpmiException("Error, Core_Root could not be determined, or points to a location that doesn't exist.");
            }

            settings.CoreRoot = defaultCoreRoot;
        }

        // Commands with their own -product_location (e.g. replay) apply it on top of this default.
        string defaultProductLocation = Path.Combine(settings.ArtifactsLocation, "bin", "coreclr", settings.Configuration);
        if (!Directory.Exists(defaultProductLocation) && requireBuiltProductDir)
        {
            throw new SpmiException("Error, incorrect product_location.");
        }

        settings.ProductLocation = defaultProductLocation;
        return settings;
    }

    public static string DefaultHostOs() =>
        OperatingSystem.IsWindows() ? "windows"
        : OperatingSystem.IsMacOS() ? "osx"
        : OperatingSystem.IsLinux() ? "linux"
        : OperatingSystem.IsFreeBSD() ? "freebsd"
        : RuntimeInformation.IsOSPlatform(OSPlatform.Create("ILLUMOS")) ? "illumos"
        : RuntimeInformation.IsOSPlatform(OSPlatform.Create("SOLARIS")) ? "solaris"
        : RuntimeInformation.IsOSPlatform(OSPlatform.Create("HAIKU")) ? "haiku"
        : throw new SpmiException($"Unknown OS: {RuntimeInformation.OSDescription}");

    public static string DefaultArch() => RuntimeInformation.OSArchitecture switch
    {
        Architecture.X64 => "x64",
        Architecture.X86 => "x86",
        Architecture.Arm => "arm",
        Architecture.Arm64 => "arm64",
        Architecture.LoongArch64 => "loongarch64",
        Architecture.RiscV64 => "riscv64",
        var other => throw new SpmiException($"Unknown architecture: {other}"),
    };

    /// <summary>First character upper-cased, the rest lower-cased (e.g. "checked" becomes "Checked").</summary>
    public static string Capitalize(string value) =>
        value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..].ToLowerInvariant();

    /// <summary>The repo containing the driver (the first ancestor with global.json and src/coreclr), else the driver's directory four levels up.</summary>
    private static string FindRepoRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "global.json")) && Directory.Exists(Path.Combine(directory.FullName, "src", "coreclr")))
            {
                return directory.FullName;
            }
        }

        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
    }
}
