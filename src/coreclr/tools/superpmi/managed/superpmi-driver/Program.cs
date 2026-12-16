// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.CommandLine;

namespace SuperPmi.Driver;

internal static class Program
{
    private static int Main(string[] args)
    {
        RootCommand root = new("superpmi-driver simplifies the use of SuperPMI: collect, replay, asmdiffs, and manage collections.");
        foreach (Command command in SpmiCommands.Create())
        {
            root.Subcommands.Add(command);
        }

        try
        {
            return root.Parse(args).Invoke(new() { EnableDefaultExceptionHandler = false });
        }
        catch (SpmiException e)
        {
            Log.Error(e.Message);
            return 1;
        }
    }
}

/// <summary>An expected failure: the message is reported and the process exits with 1.</summary>
internal sealed class SpmiException(string message) : Exception(message);
