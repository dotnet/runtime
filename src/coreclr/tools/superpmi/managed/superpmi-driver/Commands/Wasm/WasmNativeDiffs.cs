// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SuperPmi.Driver;

internal sealed record WasmNativeDiffsSettings(
    string V8Path,
    string WasmDisPath,
    string? SpmiLocation,
    string? BaseJitPath,
    string? DiffJitPath,
    List<string> JitOption,
    List<string> BaseJitOption,
    List<string> DiffJitOption,
    string? RuntimePackVersion,
    string? DotnetPath,
    string? BasePublish,
    string? DiffPublish);

/// <summary>One side's capture of a stage: its size, its (normalized) text and, for Wasm, the encoded body.</summary>
internal sealed record StageCapture(long Size, string Code, byte[]? Body)
{
    public bool SameAs(StageCapture other) =>
        Size == other.Size && Code == other.Code && (Body is null ? other.Body is null : other.Body is not null && Body.AsSpan().SequenceEqual(other.Body));
}

/// <summary>
/// wasm-native-diffs: publishes a fixed Browser fixture with a base and a diff Crossgen2 Wasm JIT (or reuses two
/// publish snapshots), then compares the fixture method's Wasm and the x64 code V8's Liftoff and TurboFan tiers
/// generate for it.
/// </summary>
internal static partial class WasmNativeDiffs
{
    private static readonly string[] s_requiredFlags =
        ["print-wasm-code-function-index", "wasm-lazy-compilation", "liftoff-only", "liftoff", "wasm-tier-up", "log-code", "prof-cpp", "logfile", "logfile-per-isolate"];

    [GeneratedRegex(@"^ \(import .* \(func\b", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex FunctionImport();

    [GeneratedRegex(@"^ \(func \$" + WasmNative.Symbol + @"(?=[\s)])[\s\S]*?^ \)$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex TargetFunction();

    public static int Compare(WasmNativeDiffsSettings args, string repo)
    {
        string? output = null;
        JsonArray commands = [];
        try
        {
            WasmNative.RequireWindowsX64("wasm-native-diffs");
            bool reuse = args.BasePublish is not null || args.DiffPublish is not null;
            bool jitOptions = args.JitOption.Count != 0 || args.BaseJitOption.Count != 0 || args.DiffJitOption.Count != 0;
            string dotnetPath = args.DotnetPath ?? Path.Combine(repo, ".dotnet", "dotnet.exe");
            if (reuse)
            {
                if (args.BasePublish is null || args.DiffPublish is null || args.BaseJitPath is not null || args.DiffJitPath is not null
                    || !string.IsNullOrEmpty(args.RuntimePackVersion) || jitOptions)
                {
                    throw new ComparisonError("Specify both publish snapshots, without JIT or pack inputs");
                }
            }
            else if (args.BaseJitPath is null || args.DiffJitPath is null || string.IsNullOrEmpty(args.RuntimePackVersion))
            {
                throw new ComparisonError("Publishing requires both JIT paths and -runtime_pack_version");
            }
            else if (!File.Exists(args.BaseJitPath) || !File.Exists(args.DiffJitPath) || !File.Exists(dotnetPath))
            {
                throw new ComparisonError("Both JIT paths and -dotnet_path must point to existing files");
            }

            dotnetPath = Path.GetFullPath(dotnetPath);
            if (!Path.GetExtension(args.V8Path).Equals(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(args.V8Path))
            {
                throw new ComparisonError("-v8_path must point to a native d8 executable, not a launcher script");
            }

            if (!File.Exists(args.WasmDisPath))
            {
                throw new ComparisonError("-wasm_dis_path must point to an existing wasm-dis executable");
            }

            string v8Path = Path.GetFullPath(args.V8Path);
            string wasmDisPath = Path.GetFullPath(args.WasmDisPath);

            output = WasmNative.MakeOutputDirectory(WasmNative.OutputRoot(args.SpmiLocation, repo), "wasm-native-diffs.");
            Console.WriteLine($"Browser Wasm native diff output: {output}");
            string version = WasmNative.Invoke([v8Path, "--version"], output, Path.Combine(output, "v8-version.log"), commands)!.Trim();
            string helpText = WasmNative.Invoke([v8Path, "--help"], output, Path.Combine(output, "v8-help.log"), commands)!;
            if (s_requiredFlags.Any(flag => !Regex.IsMatch(helpText, $@"^\s+--{Regex.Escape(flag)}(?=\s|$)", RegexOptions.Multiline | RegexOptions.CultureInvariant)))
            {
                throw new ComparisonError("d8 does not advertise the required Wasm disassembly and tier flags");
            }

            string[] labels = ["base", "diff"];
            foreach (string label in labels)
            {
                Directory.CreateDirectory(Path.Combine(output, label));
            }

            string[] snapshots;
            if (reuse)
            {
                snapshots = [Path.GetFullPath(args.BasePublish!), Path.GetFullPath(args.DiffPublish!)];
            }
            else
            {
                string fixture = Path.Combine(output, "fixture");
                CopyTree(Path.Combine(repo, "src", "coreclr", "scripts", "wasm-native-diffs"), fixture);
                File.Copy(Path.Combine(repo, "global.json"), Path.Combine(fixture, "global.json"));
                File.Copy(Path.Combine(repo, "NuGet.Config"), Path.Combine(fixture, "NuGet.Config"));
                string sdkVersion = WasmNative.Invoke([dotnetPath, "--version"], fixture, Path.Combine(output, "sdk-version.log"), commands)!.Trim();
                snapshots = [.. labels.Select(label => Path.Combine(output, label))];
                Publish(args, dotnetPath, fixture, snapshots[0], sdkVersion, Path.GetFullPath(args.BaseJitPath!), [.. args.JitOption, .. args.BaseJitOption], commands);
                Publish(args, dotnetPath, fixture, snapshots[1], sdkVersion, Path.GetFullPath(args.DiffJitPath!), [.. args.JitOption, .. args.DiffJitOption], commands);
            }

            (string Module, long Index, JsonObject Manifest)[] sidesInputs = [.. snapshots.Select(LoadSnapshot)];
            foreach (string key in new[] { "app_il_sha256", "crossgen2_sha256", "browser_host_sha256", "browser_pack_version", "sdk_version" })
            {
                if (!JsonNode.DeepEquals(WasmNative.Property(sidesInputs[0].Manifest, key), WasmNative.Property(sidesInputs[1].Manifest, key)))
                {
                    throw new ComparisonError($"Publish snapshots disagree on {key}");
                }
            }

            List<List<(string Stage, StageCapture Capture)>> sides = [];
            for (int i = 0; i < labels.Length; i++)
            {
                (string module, long index, _) = sidesInputs[i];
                string side = Path.Combine(output, labels[i]);
                List<(string Stage, StageCapture Capture)> results = [("Wasm", CaptureWasm(wasmDisPath, module, index, side, commands))];
                foreach (string tier in WasmNative.TierNames)
                {
                    results.Add((tier, CaptureNative(v8Path, module, index, tier, side, commands)));
                }

                sides.Add(results);
            }

            JsonObject stages = [];
            bool anyChanged = false;
            List<string> markdown =
            [
                "# Browser/Wasm -> V8 x64", "", $"`{WasmNative.Method}` ({version}); **1/1 matched per stage**.", "",
                "| Stage | Changed bodies | Base bytes | Diff bytes | Delta | Disassembly |",
                "| --- | ---: | ---: | ---: | ---: | --- |",
            ];
            for (int s = 0; s < sides[0].Count; s++)
            {
                string stage = sides[0][s].Stage;
                StageCapture a = sides[0][s].Capture, b = sides[1][s].Capture;
                bool changed = !a.SameAs(b);
                anyChanged |= changed;
                stages[stage] = new JsonObject
                {
                    ["selected"] = 1, ["matched"] = 1, ["changed"] = changed ? 1 : 0,
                    ["base_bytes"] = a.Size, ["diff_bytes"] = b.Size, ["delta_bytes"] = b.Size - a.Size,
                };
                string suffix = stage == "Wasm" ? "wat" : "dasm";
                string links = $"[base](base/{stage}.{suffix}), [diff](diff/{stage}.{suffix})";
                if (changed)
                {
                    List<string> delta = UnifiedDiff.Generate(a.Code.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n'), b.Code.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n'), $"base/{stage}", $"diff/{stage}");
                    if (delta.Count == 0 && stage == "Wasm")
                    {
                        delta = UnifiedDiff.Generate([Convert.ToHexStringLower(a.Body!)], [Convert.ToHexStringLower(b.Body!)], "base/Wasm bytes", "diff/Wasm bytes");
                    }

                    File.WriteAllText(Path.Combine(output, $"{stage}.diff"), string.Join("\n", delta) + "\n");
                    links += $", [patch]({stage}.diff)";
                }

                markdown.Add($"| {stage} | {(changed ? 1 : 0)} | {a.Size} | {b.Size} | {WasmNative.FormatDelta(b.Size - a.Size)} | {links} |");
            }

            markdown.AddRange(
            [
                "", "Wasm bytes include locals. Native byte counts are V8's reported instruction sizes, not performance measurements.",
                "", "See [commands.json](commands.json) for exact arguments and working directories.",
            ]);
            File.WriteAllText(Path.Combine(output, "summary.md"), string.Join("\n", markdown) + "\n");
            WasmNative.WriteJson(Path.Combine(output, "result.json"), new JsonObject
            {
                ["schema_version"] = 1,
                ["status"] = anyChanged ? "changed" : "unchanged",
                ["method"] = WasmNative.Method,
                ["module"] = WasmNative.Module,
                ["v8"] = version,
                ["host"] = "windows-x64",
                ["target"] = "browser-wasm",
                ["common_v8_flags"] = WasmNative.StringArray(WasmNative.CommonV8Flags),
                ["tier_flags"] = WasmNative.TierFlagsJson(),
                ["stages"] = stages,
                ["base"] = SnapshotResult(sidesInputs[0], snapshots[0]),
                ["diff"] = SnapshotResult(sidesInputs[1], snapshots[1]),
            });
            Console.WriteLine(string.Join("\n", markdown));
            return 0;
        }
        catch (Exception e) when (IsExpected(e))
        {
            if (output is not null)
            {
                WasmNative.WriteJson(Path.Combine(output, "result.json"), new JsonObject { ["schema_version"] = 1, ["status"] = "incomplete", ["error"] = e.Message });
            }

            Console.Error.WriteLine($"Error: {e.Message}");
            return 1;
        }
        finally
        {
            if (output is not null)
            {
                WasmNative.WriteJson(Path.Combine(output, "commands.json"), commands);
            }
        }
    }

    /// <summary>The failures the comparison reports instead of crashing on: its own, I/O, process start and malformed data.</summary>
    public static bool IsExpected(Exception e) =>
        e is ComparisonError or IOException or UnauthorizedAccessException or Win32Exception or FormatException or InvalidDataException
            or KeyNotFoundException or System.Text.Json.JsonException or OverflowException or ArgumentException or InvalidCastException;

    private static JsonObject SnapshotResult((string Module, long Index, JsonObject Manifest) side, string snapshot)
    {
        JsonObject result = (JsonObject)side.Manifest.DeepClone();
        result["function_index"] = side.Index;
        result["snapshot"] = snapshot;
        return result;
    }

    private static void CopyTree(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        }

        foreach (string directory in Directory.GetDirectories(source))
        {
            CopyTree(directory, Path.Combine(destination, Path.GetFileName(directory)));
        }
    }

    private static void Publish(WasmNativeDiffsSettings args, string dotnetPath, string fixture, string snapshot, string sdkVersion, string jit, List<string> options, JsonArray commands)
    {
        string packages = Path.GetFullPath(Environment.GetEnvironmentVariable("NUGET_PACKAGES")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"));
        options = WasmNative.NormalizeJitOptions(options);
        string version = args.RuntimePackVersion!;
        Dictionary<string, string> environment = new()
        {
            ["FixtureJitPath"] = jit,
            ["FixtureJitOptions"] = string.Join(";", options.Select(option => "--codegenopt:" + option)),
        };
        string publishDir = Path.Combine(snapshot, "publish");
        WasmNative.Invoke(
            [dotnetPath, "publish", "Fixture.csproj", "-c", "Release", "-o", publishDir,
             $"-bl:{Path.Combine(snapshot, "publish.binlog")}", "-p:ImportDirectoryBuildProps=false",
             "-p:ImportDirectoryBuildTargets=false", $"-p:RestorePackagesPath={packages}",
             $"-p:RuntimeFrameworkVersion={version}"],
            fixture, Path.Combine(snapshot, "publish.log"), commands, environment);

        string intermediate = Path.Combine(fixture, "obj", "Release", "net12.0");
        string r2r = Path.Combine(intermediate, "R2R");
        string module = Path.Combine(publishDir, "wwwroot", "_framework", WasmNative.Module + ".wasm");
        string moduleHash = WasmNative.Sha256(module);
        if (WasmNative.Sha256(Path.Combine(r2r, Path.GetFileName(module))) != moduleHash)
        {
            throw new ComparisonError($"Staged module does not match Crossgen2 output: {module}");
        }

        string symbols = Path.Combine(snapshot, WasmNative.Module + ".symbols");
        File.Copy(Path.Combine(r2r, Path.GetFileName(symbols)), symbols, overwrite: true);
        string crossgen2 = File.ReadAllText(Path.Combine(intermediate, "FixtureCrossgen2Path.txt")).Trim();
        string expectedCrossgen2 = Path.Combine(packages, "microsoft.netcore.app.crossgen2.win-x64", version, "tools", "crossgen2.exe");
        if (!string.Equals(Path.GetFullPath(crossgen2), Path.GetFullPath(expectedCrossgen2), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new ComparisonError($"Expected {expectedCrossgen2}, but the SDK resolved {crossgen2}");
        }

        WasmNative.WriteJson(Path.Combine(snapshot, "publish.json"), new JsonObject
        {
            ["schema_version"] = 1,
            ["module_sha256"] = moduleHash,
            ["symbols_sha256"] = WasmNative.Sha256(symbols),
            ["app_il_sha256"] = WasmNative.Sha256(Path.Combine(intermediate, WasmNative.Module + ".dll")),
            ["browser_host_sha256"] = WasmNative.Sha256(Path.Combine(Path.GetDirectoryName(module)!, "dotnet.native.wasm")),
            ["browser_pack_version"] = version,
            ["crossgen2_sha256"] = WasmNative.Sha256(crossgen2),
            ["sdk_version"] = sdkVersion,
            ["jit"] = jit,
            ["jit_sha256"] = WasmNative.Sha256(jit),
            ["jit_options"] = WasmNative.StringArray(options),
        });
        // Keep the same IL and compilation paths but force Crossgen2 to run again for the other JIT.
        Directory.Move(r2r, Path.Combine(snapshot, "crossgen2"));
    }

    private static (string Module, long Index, JsonObject Manifest) LoadSnapshot(string snapshot)
    {
        JsonObject manifest = WasmNative.ReadJsonObject(Path.Combine(snapshot, "publish.json"));
        if (!WasmNative.IsSchemaVersion1(manifest))
        {
            throw new ComparisonError($"Unsupported publish snapshot: {snapshot}");
        }

        string module = Path.Combine(snapshot, "publish", "wwwroot", "_framework", WasmNative.Module + ".wasm");
        string symbols = Path.Combine(snapshot, WasmNative.Module + ".symbols");
        foreach ((string path, string key) in new[] { (module, "module_sha256"), (symbols, "symbols_sha256"), (Path.Combine(Path.GetDirectoryName(module)!, "dotnet.native.wasm"), "browser_host_sha256") })
        {
            if (WasmNative.Sha256(path) != WasmNative.String(manifest, key))
            {
                throw new ComparisonError($"Snapshot hash mismatch: {path}");
            }
        }

        List<string> indices = [];
        foreach (string line in File.ReadLines(symbols))
        {
            int separator = line.IndexOf(':');
            if (separator >= 0 && line[(separator + 1)..] == WasmNative.Symbol)
            {
                indices.Add(line[..separator]);
            }
        }

        if (indices.Count != 1 || !long.TryParse(indices[0], NumberStyles.None, CultureInfo.InvariantCulture, out long index))
        {
            throw new ComparisonError($"Expected one function index for {WasmNative.Symbol} in {symbols}, found [{string.Join(", ", indices.Select(text => $"'{text}'"))}]");
        }

        return (module, index, manifest);
    }

    private static StageCapture CaptureWasm(string wasmDisPath, string module, long index, string output, JsonArray commands)
    {
        string wat = WasmNative.Invoke([wasmDisPath, module], output, Path.Combine(output, "module.wat"), commands)!;
        // In this fixture function indices are code-section ordinals: it has no function imports.
        if (FunctionImport().IsMatch(wat))
        {
            throw new ComparisonError($"Unexpected function imports in {module}");
        }

        MatchCollection functions = TargetFunction().Matches(wat);
        if (functions.Count != 1)
        {
            throw new ComparisonError($"Expected one named Wasm body for {WasmNative.Symbol} in {module}");
        }

        string text = functions[0].Value + "\n";
        byte[] body = WasmNative.WasmBody(File.ReadAllBytes(module), index);
        File.WriteAllText(Path.Combine(output, "Wasm.wat"), text);
        return new StageCapture(body.Length, text, body);
    }

    private static StageCapture CaptureNative(string v8Path, string module, long index, string tier, string output, JsonArray commands)
    {
        string logPath = Path.Combine(output, $"{tier}.log");
        string codeLog = Path.Combine(output, $"{tier}.v8.log");
        string log = WasmNative.Invoke(
            [v8Path, .. WasmNative.CommonV8Flags, .. WasmNative.TierFlags(tier), $"--logfile={codeLog}",
             $"--print-wasm-code-function-index={index}", "./main.mjs", "--", "21"],
            Path.GetDirectoryName(Path.GetDirectoryName(module))!, logPath, commands)!;
        (long size, string text) result;
        try
        {
            result = WasmNative.ParseNative(log, index, tier, WasmNative.ReadLibraryRanges(codeLog));
        }
        catch (ComparisonError e)
        {
            throw new ComparisonError($"{e.Message}; see {logPath}");
        }

        File.WriteAllText(Path.Combine(output, $"{tier}.dasm"), result.text);
        return new StageCapture(result.size, result.text, null);
    }
}
