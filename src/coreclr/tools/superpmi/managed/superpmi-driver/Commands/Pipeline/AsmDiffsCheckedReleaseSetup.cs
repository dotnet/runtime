// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;

namespace SuperPmi.Driver;

/// <summary>
/// setup-asmdiffs-checked-release: creates the Helix correlation payload for asmdiffs between the Checked and
/// Release JITs, and sets the pipeline variables:
/// <code>
/// &lt;source_directory&gt;\payload       superpmi.exe, mcs.exe, superpmi-driver.exe from the Checked build
/// &lt;source_directory&gt;\payload\base  the Checked JITs
/// &lt;source_directory&gt;\payload\diff  the Release JITs
/// </code>
/// </summary>
internal static class AsmDiffsCheckedReleaseSetup
{
    internal sealed record Settings(string Arch, string SourceDirectory, string CheckedDirectory, string ReleaseDirectory)
    {
        public static Settings Create(string? arch, string? sourceDirectory, string? checkedDirectory, string? releaseDirectory)
        {
            CoreclrSettings coreclr = CoreclrSettings.Create(arch: arch, defaultBuildType: "Checked");
            PipelineUtil.RequireDirectory(sourceDirectory, "source_directory doesn't exist");
            PipelineUtil.RequireDirectory(checkedDirectory, "checked_directory doesn't exist");
            PipelineUtil.RequireDirectory(releaseDirectory, "release_directory doesn't exist");
            return new Settings(coreclr.Arch, sourceDirectory!, checkedDirectory!, releaseDirectory!);
        }
    }

    public static int Run(Settings settings)
    {
        string correlationPayloadDirectory = Path.Combine(settings.SourceDirectory, "payload");
        string baseJitDirectory = Path.Combine(correlationPayloadDirectory, "base");
        string diffJitDirectory = Path.Combine(correlationPayloadDirectory, "diff");

        Console.WriteLine($"Copying base Checked binaries {settings.CheckedDirectory} -> {baseJitDirectory}");
        FileUtil.CopyDirectory(settings.CheckedDirectory, baseJitDirectory, verboseCopy: true, match: MatchJitFiles);

        Console.WriteLine($"Copying diff Release binaries {settings.ReleaseDirectory} -> {diffJitDirectory}");
        FileUtil.CopyDirectory(settings.ReleaseDirectory, diffJitDirectory, verboseCopy: true, match: MatchJitFiles);

        // The SuperPMI tools go directly in the root of the correlation payload directory.
        Console.WriteLine($"Copying SuperPMI tools {settings.CheckedDirectory} -> {correlationPayloadDirectory}");
        FileUtil.CopyDirectory(settings.CheckedDirectory, correlationPayloadDirectory, verboseCopy: true, match: MatchSuperPmiToolFiles);
        PipelineUtil.VerifyDriverCopied(correlationPayloadDirectory, targetWindows: true);

        PipelineUtil.SetHelixPipelineVariables(correlationPayloadDirectory, settings.Arch);
        return 0;
    }

    /// <summary>
    /// The fully specified Windows JITs (e.g. clrjit_win_x64_x64.dll), not the osx cross-compilers or the
    /// "default" clrjit.dll.
    /// </summary>
    private static bool MatchJitFiles(string fullPath)
    {
        string fileName = Path.GetFileName(fullPath);
        return fileName.StartsWith("clrjit_", StringComparison.Ordinal) && fileName.EndsWith(".dll", StringComparison.Ordinal) && !fileName.Contains("osx", StringComparison.Ordinal);
    }

    private static bool MatchSuperPmiToolFiles(string fullPath)
    {
        string fileName = Path.GetFileName(fullPath);
        return fileName is "superpmi.exe" or "mcs.exe" || PipelineUtil.IsDriverFile(fileName, targetWindows: true);
    }
}
