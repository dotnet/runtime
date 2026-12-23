// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.CommandLine;

namespace SuperPmi.Driver;

/// <summary>The driver's commands; each Commands/&lt;module&gt; folder adds its own.</summary>
internal static partial class SpmiCommands
{
    public static List<Command> Create()
    {
        List<Command> commands = [];
        AddSuperPmiCommands(commands);
        AddHelixCommands(commands);
        AddCollectionCommands(commands);
        AddPipelineCommands(commands);
        AddWasmCommands(commands);
        return commands;
    }

    /// <summary>collect, replay, asmdiffs, tpdiff, metricdiff, upload, upload-private, download, list-collections, merge-mch, summarize.</summary>
    static partial void AddSuperPmiCommands(List<Command> commands);

    /// <summary>The Helix work items of the replay and diffs pipelines (helix-replay, helix-diffs, helix-asmdiffs-checked-release).</summary>
    static partial void AddHelixCommands(List<Command> commands);

    /// <summary>The Helix collection work items (collect-benchmarks, collect-aspnet, collect-aspnet2, collect-nativeaot-app).</summary>
    static partial void AddCollectionCommands(List<Command> commands);

    /// <summary>The build agent steps around the Helix jobs (setup-diffs, setup-replay, setup-asmdiffs-checked-release, summarize-diffs).</summary>
    static partial void AddPipelineCommands(List<Command> commands);

    /// <summary>wasm-native-diffs and wasm-native-corpus.</summary>
    static partial void AddWasmCommands(List<Command> commands);
}
