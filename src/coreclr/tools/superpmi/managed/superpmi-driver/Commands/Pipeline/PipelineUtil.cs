// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;

namespace SuperPmi.Driver;

/// <summary>Helpers shared by the build agent setup steps.</summary>
internal static class PipelineUtil
{
    public static string DriverFileName(bool targetWindows) => targetWindows ? Driver.Name + ".exe" : Driver.Name;

    /// <summary>The driver executable and its symbols, which Helix work items run from the correlation payload.</summary>
    public static bool IsDriverFile(string fileName, bool targetWindows) =>
        targetWindows
            ? fileName is Driver.Name + ".exe" or Driver.Name + ".pdb"
            : fileName is Driver.Name or Driver.Name + ".dbg";

    public static void VerifyDriverCopied(string correlationPayloadDirectory, bool targetWindows)
    {
        string driver = Path.Combine(correlationPayloadDirectory, DriverFileName(targetWindows));
        if (!File.Exists(driver))
        {
            throw new SpmiException($"Error: {driver} not found; was {Driver.Name} built into the product directory?");
        }
    }

    public static void RequireDirectory(string? path, string message)
    {
        if (!Directory.Exists(path))
        {
            throw new SpmiException(message);
        }
    }

    public static void SetHelixPipelineVariables(string correlationPayloadDirectory, string arch)
    {
        const string HelixSourcePrefix = "official";
        const string Creator = "";

        Console.WriteLine("Setting pipeline variables:");
        FileUtil.SetPipelineVariable("CorrelationPayloadDirectory", correlationPayloadDirectory);
        FileUtil.SetPipelineVariable("Architecture", arch);
        FileUtil.SetPipelineVariable("Creator", Creator);
        FileUtil.SetPipelineVariable("HelixSourcePrefix", HelixSourcePrefix);
    }
}
