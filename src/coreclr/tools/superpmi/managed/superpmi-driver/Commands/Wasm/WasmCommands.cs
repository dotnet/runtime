// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.CommandLine;

namespace SuperPmi.Driver;

internal static partial class SpmiCommands
{
    static partial void AddWasmCommands(List<Command> commands)
    {
        commands.Add(CreateWasmNativeDiffsCommand());
        commands.Add(CreateWasmNativeCorpusCommand());
    }

    private static Option<List<string>> AppendOption(string name, string? description = null) =>
        new(name) { Description = description, AllowMultipleArgumentsPerToken = false, DefaultValueFactory = _ => [] };

    private static Command CreateWasmNativeDiffsCommand()
    {
        Option<string> v8Path = new("-v8_path") { Description = "Path to a pinned Windows x64 d8 executable with disassembly enabled", Required = true };
        Option<string> wasmDisPath = new("-wasm_dis_path") { Description = "Path to Binaryen wasm-dis", Required = true };
        Option<string?> spmiLocation = new("-spmi_location") { Description = "Output root (defaults to SUPERPMI_CACHE_DIRECTORY or artifacts/spmi)" };
        Option<string?> baseJitPath = new("-base_jit_path") { Description = "Baseline Crossgen2 Wasm JIT" };
        Option<string?> diffJitPath = new("-diff_jit_path") { Description = "Candidate Crossgen2 Wasm JIT" };
        Option<List<string>> jitOption = AppendOption("-jitoption", "JIT option (key=value) for both publishes; repeatable");
        Option<List<string>> baseJitOption = AppendOption("-base_jit_option", "Baseline-only JIT option (key=value); repeatable");
        Option<List<string>> diffJitOption = AppendOption("-diff_jit_option", "Candidate-only JIT option (key=value); repeatable");
        Option<string?> runtimePackVersion = new("-runtime_pack_version") { Description = "Matching .NET 12 Browser runtime, Wasm SDK and Crossgen2 pack version" };
        Option<string?> dotnetPath = new("-dotnet_path") { Description = "Path to dotnet with a compatible .NET 12 SDK" };
        Option<string?> basePublish = new("-base_publish") { Description = "Base snapshot directory from a previous run" };
        Option<string?> diffPublish = new("-diff_publish") { Description = "Diff snapshot directory from a previous run" };

        Command command = new("wasm-native-diffs", "Compare Browser ReadyToRun Wasm and V8 native code.")
        {
            v8Path, wasmDisPath, spmiLocation, baseJitPath, diffJitPath, jitOption, baseJitOption, diffJitOption,
            runtimePackVersion, dotnetPath, basePublish, diffPublish,
        };
        command.SetAction(result => WasmNativeDiffs.Compare(
            new WasmNativeDiffsSettings(
                result.GetValue(v8Path)!,
                result.GetValue(wasmDisPath)!,
                result.GetValue(spmiLocation),
                result.GetValue(baseJitPath),
                result.GetValue(diffJitPath),
                result.GetValue(jitOption)!,
                result.GetValue(baseJitOption)!,
                result.GetValue(diffJitOption)!,
                result.GetValue(runtimePackVersion),
                result.GetValue(dotnetPath),
                result.GetValue(basePublish),
                result.GetValue(diffPublish)),
            CoreclrSettings.Create().RuntimeRepoLocation));
        return command;
    }

    private static Command CreateWasmNativeCorpusCommand()
    {
        Option<List<string>> collectionPartition = AppendOption("-collection_partition", "A staged Browser SuperPMI partition (its binaries directory); repeatable");
        Option<string?> crossgen2ReferenceDirectory = new("-crossgen2_reference_directory");
        Option<bool> crossgen2Composite = new("--crossgen2_composite") { Description = "Compile each partition in its own composite version bubble" };
        Option<string?> crossgen2Path = new("-crossgen2_path");
        Option<string?> baseJitPath = new("-base_jit_path");
        Option<string?> diffJitPath = new("-diff_jit_path");
        Option<List<string>> baseJitOption = AppendOption("-base_jit_option");
        Option<List<string>> diffJitOption = AppendOption("-diff_jit_option");
        Option<bool> publishOnly = new("--publish_only") { Description = "Prepare the pair of module sets without running V8" };
        Option<string?> modules = new("-modules") { Description = "Reuse a previously prepared corpus output directory" };
        Option<string?> v8Path = new("-v8_path");
        Option<string?> spmiLocation = new("-spmi_location");

        Command command = new("wasm-native-corpus", "Compare V8 native code for Browser SuperPMI collection inputs.")
        {
            collectionPartition, crossgen2ReferenceDirectory, crossgen2Composite, crossgen2Path, baseJitPath, diffJitPath,
            baseJitOption, diffJitOption, publishOnly, modules, v8Path, spmiLocation,
        };
        command.SetAction(result => WasmNativeCorpus.Compare(
            new WasmNativeCorpusSettings(
                result.GetValue(collectionPartition)!,
                result.GetValue(crossgen2ReferenceDirectory),
                result.GetValue(crossgen2Composite),
                result.GetValue(crossgen2Path),
                result.GetValue(baseJitPath),
                result.GetValue(diffJitPath),
                result.GetValue(baseJitOption)!,
                result.GetValue(diffJitOption)!,
                result.GetValue(publishOnly),
                result.GetValue(modules),
                result.GetValue(v8Path),
                result.GetValue(spmiLocation)),
            CoreclrSettings.Create().RuntimeRepoLocation));
        return command;
    }
}
