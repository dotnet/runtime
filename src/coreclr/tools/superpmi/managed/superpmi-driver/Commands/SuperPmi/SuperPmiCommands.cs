// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.CommandLine;

namespace SuperPmi.Driver;

internal static partial class SpmiCommands
{
    static partial void AddSuperPmiCommands(List<Command> commands)
    {
        commands.Add(CreateSuperPmiCommand("collect", "Automate a SuperPMI collection.", SuperPmiOptions.AddCollectOptions));
        commands.Add(CreateSuperPmiCommand("replay", "Run SuperPMI replay on one or more collections.", SuperPmiOptions.AddReplayOptions));
        commands.Add(CreateSuperPmiCommand("asmdiffs", "Run SuperPMI ASM diffs on one or more collections.", SuperPmiOptions.AddAsmDiffsOptions));
        commands.Add(CreateSuperPmiCommand("tpdiff", "Measure throughput using PIN on one or more collections.", SuperPmiOptions.AddThroughputDiffOptions));
        commands.Add(CreateSuperPmiCommand("metricdiff", "Measure JIT metric differences (for all metrics in the -details CSV, such as memory allocations) on one or more collections.", SuperPmiOptions.AddMetricDiffOptions));
        commands.Add(CreateSuperPmiCommand("upload", "Upload a collection to SuperPMI Azure storage.", SuperPmiOptions.AddUploadOptions));
        commands.Add(CreateSuperPmiCommand("upload-private", "Upload a collection to a local file system path.", SuperPmiOptions.AddUploadPrivateOptions));
        commands.Add(CreateSuperPmiCommand("download", """
            Download collections from SuperPMI Azure storage.
            Normally, collections are automatically downloaded to a local cache
            as part of doing a 'replay' operation. This command allows you to
            download without doing a 'replay'.
            """, SuperPmiOptions.AddDownloadOptions));
        commands.Add(CreateSuperPmiCommand("list-collections", "List the existing collections in the SuperPMI Azure storage.", SuperPmiOptions.AddListCollectionsOptions));
        commands.Add(CreateSuperPmiCommand("merge-mch", """
            Utility command to merge MCH files. This is a thin wrapper around
            'mcs -merge -recursive -dedup -thin' followed by 'mcs -toc'.
            """, SuperPmiOptions.AddMergeMchOptions));
        commands.Add(CreateSuperPmiCommand("summarize", "Summarize multiple .json summaries created by --summary_as_json into a single .md file.", SuperPmiOptions.AddSummarizeOptions));
    }

    private static Command CreateSuperPmiCommand(string mode, string description, System.Action<SuperPmiOptions> addOptions)
    {
        Command command = new(mode, description);
        SuperPmiOptions options = new(command);
        addOptions(options);
        command.SetAction(result => SuperPmiMain.Run(SuperPmiSettings.Create(mode, result, options)));
        return command;
    }
}
