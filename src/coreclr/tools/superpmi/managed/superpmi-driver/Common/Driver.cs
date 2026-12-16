// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;

namespace SuperPmi.Driver;

/// <summary>This driver itself: its name, and running another of its commands as a subprocess.</summary>
internal static class Driver
{
    public const string Name = "superpmi-driver";

    /// <summary>The command line to run another command of this driver as a subprocess.</summary>
    public static List<string> Command(string command, params IEnumerable<string> arguments)
    {
        string processPath = Environment.ProcessPath ?? throw new SpmiException("Unable to determine the driver's path.");
        List<string> commandLine = [processPath];

        // Under `dotnet exec superpmi-driver.dll` (not published), the host needs the assembly path.
        if (Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            commandLine.Add(Path.Combine(AppContext.BaseDirectory, Name + ".dll"));
        }

        commandLine.Add(command);
        commandLine.AddRange(arguments);
        return commandLine;
    }
}
