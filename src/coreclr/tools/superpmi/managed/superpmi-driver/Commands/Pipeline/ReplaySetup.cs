// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;

namespace SuperPmi.Driver;

/// <summary>
/// setup-replay: creates the Helix correlation payload (&lt;source_directory&gt;/payload) with the clrjit_*.dll
/// cross-targeting JITs, superpmi.exe, mcs.exe and superpmi-driver.exe, and sets the pipeline variables.
/// </summary>
internal static class ReplaySetup
{
    private static readonly string[] s_validTypes = ["standard", "apx", "wasm"];

    internal sealed record Settings(string Arch, string Type, string SourceDirectory, string ProductDirectory)
    {
        public static Settings Create(string? arch, string type, string sourceDirectory, string productDirectory)
        {
            CoreclrSettings coreclr = CoreclrSettings.Create(arch: arch, defaultBuildType: "Checked");
            PipelineUtil.RequireDirectory(sourceDirectory, "source_directory doesn't exist");
            PipelineUtil.RequireDirectory(productDirectory, "product_directory doesn't exist");
            if (Array.IndexOf(s_validTypes, type) < 0)
            {
                throw new SpmiException($"Invalid type \"{type}\"");
            }

            return new Settings(coreclr.Arch, type, sourceDirectory, productDirectory);
        }
    }

    public static int Run(Settings settings)
    {
        string correlationPayloadDirectory = Path.Combine(settings.SourceDirectory, "payload");

        Console.WriteLine($"Copying binaries {settings.ProductDirectory} -> {correlationPayloadDirectory}");
        FileUtil.CopyDirectory(settings.ProductDirectory, correlationPayloadDirectory, verboseOutput: true, match: MatchCorrelationFiles);
        PipelineUtil.VerifyDriverCopied(correlationPayloadDirectory, targetWindows: true);

        PipelineUtil.SetHelixPipelineVariables(correlationPayloadDirectory, settings.Arch);
        return 0;
    }

    private static bool MatchCorrelationFiles(string fullPath)
    {
        string fileName = Path.GetFileName(fullPath);
        return (fileName.StartsWith("clrjit_", StringComparison.Ordinal) && fileName.EndsWith(".dll", StringComparison.Ordinal) && !fileName.Contains("osx", StringComparison.Ordinal))
            || fileName is "superpmi.exe" or "mcs.exe"
            || PipelineUtil.IsDriverFile(fileName, targetWindows: true);
    }
}
