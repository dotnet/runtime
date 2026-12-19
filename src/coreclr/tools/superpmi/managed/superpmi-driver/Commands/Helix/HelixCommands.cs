// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;

namespace SuperPmi.Driver;

internal static partial class SpmiCommands
{
    static partial void AddHelixCommands(List<Command> commands)
    {
        commands.Add(HelixReplay.CreateCommand());
        commands.Add(HelixDiffs.CreateCommand());
        commands.Add(HelixAsmDiffsCheckedRelease.CreateCommand());
    }
}

/// <summary>Shared pieces of the Helix work items, which run from the root of the correlation payload.</summary>
internal static class HelixUtil
{
    /// <summary>
    /// The correlation payload root: the directory containing the driver. It is also used as Core_Root, where the
    /// superpmi tools (superpmi, mcs) are expected to be found.
    /// </summary>
    public static string PayloadDirectory { get; } = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);

    /// <summary>The non-wasm JIT name used by the replay / checked-release work items, e.g. clrjit_win_x64_x64.dll.</summary>
    public static string ClrJitDllName(string platform, string arch, string hostArch)
    {
        string osName = arch.StartsWith("arm", StringComparison.Ordinal) ? "universal"
            : platform.Equals("windows", StringComparison.OrdinalIgnoreCase) ? "win"
            : "unix";
        return $"clrjit_{osName}_{arch}_{hostArch}.dll";
    }

    public static string Require(string? value, string optionName) =>
        value ?? throw new SpmiException($"Option '{optionName}' is required.");
}
