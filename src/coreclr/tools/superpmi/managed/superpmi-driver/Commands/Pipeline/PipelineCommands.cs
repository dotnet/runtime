// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.CommandLine;

namespace SuperPmi.Driver;

internal static partial class SpmiCommands
{
    static partial void AddPipelineCommands(List<Command> commands)
    {
        commands.Add(CreateSetupDiffsCommand());
        commands.Add(CreateSetupReplayCommand());
        commands.Add(CreateSetupAsmDiffsCheckedReleaseCommand());
        commands.Add(CreateSummarizeDiffsCommand());
    }

    private static Option<string> PipelineOption(string name, string description, bool required = false) =>
        new(name) { Description = description, Required = required };

    private static Command CreateSetupDiffsCommand()
    {
        Option<string> arch = PipelineOption("-arch", "Architecture", required: true);
        Option<string> platform = PipelineOption("-platform", "OS platform", required: true);
        Option<string> type = PipelineOption("-type", "Type of diff (asmdiffs, tpdiff, metricdiff, all)", required: true);
        Option<string> sourceDirectory = PipelineOption("-source_directory", "Path to the root directory of the dotnet/runtime source tree", required: true);
        Option<string> checkedDirectory = PipelineOption("-checked_directory", "Path to the directory containing built checked binaries (e.g., <source_directory>/artifacts/bin/coreclr/windows.x64.Checked)");
        Option<string> releaseDirectory = PipelineOption("-release_directory", "Path to the directory containing built release binaries (e.g., <source_directory>/artifacts/bin/coreclr/windows.x64.Release)");

        Command command = new("setup-diffs", "Prepare the Helix correlation payload and pipeline variables for the SuperPMI diffs pipeline.")
        {
            arch, platform, type, sourceDirectory, checkedDirectory, releaseDirectory,
        };
        command.SetAction(r => DiffsSetup.Run(DiffsSetup.Settings.Create(
            r.GetValue(arch)!, r.GetValue(platform)!, r.GetValue(type)!, r.GetValue(sourceDirectory)!, r.GetValue(checkedDirectory), r.GetValue(releaseDirectory))));
        return command;
    }

    private static Command CreateSetupReplayCommand()
    {
        Option<string> arch = PipelineOption("-arch", "Architecture");
        Option<string> type = PipelineOption("-type", "Type of replay (standard, apx, wasm)", required: true);
        Option<string> sourceDirectory = PipelineOption("-source_directory", "Path to the root directory of the dotnet/runtime source tree", required: true);
        Option<string> productDirectory = PipelineOption("-product_directory", "path to the directory containing binaries", required: true);

        Command command = new("setup-replay", "Prepare the Helix correlation payload and pipeline variables for the SuperPMI replay pipeline.")
        {
            arch, type, sourceDirectory, productDirectory,
        };
        command.SetAction(r => ReplaySetup.Run(ReplaySetup.Settings.Create(
            r.GetValue(arch), r.GetValue(type)!, r.GetValue(sourceDirectory)!, r.GetValue(productDirectory)!)));
        return command;
    }

    private static Command CreateSetupAsmDiffsCheckedReleaseCommand()
    {
        Option<string> arch = PipelineOption("-arch", "Architecture");
        Option<string> sourceDirectory = PipelineOption("-source_directory", "path to the directory of the dotnet/runtime source tree");
        Option<string> checkedDirectory = PipelineOption("-checked_directory", "path to the directory containing checked binaries (e.g., <source_directory>/artifacts/bin/coreclr/windows.x64.Checked)");
        Option<string> releaseDirectory = PipelineOption("-release_directory", "path to the directory containing release binaries (e.g., <source_directory>/artifacts/bin/coreclr/windows.x64.Release)");

        Command command = new("setup-asmdiffs-checked-release", "Prepare the Helix correlation payload and pipeline variables for the SuperPMI asmdiffs checked release pipeline.")
        {
            arch, sourceDirectory, checkedDirectory, releaseDirectory,
        };
        command.SetAction(r => AsmDiffsCheckedReleaseSetup.Run(AsmDiffsCheckedReleaseSetup.Settings.Create(
            r.GetValue(arch), r.GetValue(sourceDirectory), r.GetValue(checkedDirectory), r.GetValue(releaseDirectory))));
        return command;
    }

    private static Command CreateSummarizeDiffsCommand()
    {
        Option<string> diffSummaryDir = PipelineOption("-diff_summary_dir", "Path to diff summary directory", required: true);
        Option<string> arch = PipelineOption("-arch", "Architecture", required: true);
        Option<string> platform = PipelineOption("-platform", "OS platform", required: true);
        Option<string> type = PipelineOption("-type", "Type of diff (asmdiffs, tpdiff, metricdiff, all)", required: true);
        Option<string> sourceDirectory = PipelineOption("-source_directory", "Path to the root directory of the dotnet/runtime source tree", required: true);

        Command command = new("summarize-diffs", "Summarize the diffs found in all partitions into one markdown summary and print it.")
        {
            diffSummaryDir, arch, platform, type, sourceDirectory,
        };
        command.SetAction(r => DiffsSummarize.Run(DiffsSummarize.Settings.Create(
            r.GetValue(diffSummaryDir)!, r.GetValue(arch)!, r.GetValue(platform)!, r.GetValue(type)!, r.GetValue(sourceDirectory)!)));
        return command;
    }
}
