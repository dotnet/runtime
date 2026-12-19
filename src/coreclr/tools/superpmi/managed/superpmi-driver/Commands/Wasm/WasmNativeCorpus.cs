// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Counts = System.Collections.Generic.OrderedDictionary<string, long>;

namespace SuperPmi.Driver;

internal sealed record WasmNativeCorpusSettings(
    List<string> CollectionPartition,
    string? Crossgen2ReferenceDirectory,
    bool Crossgen2Composite,
    string? Crossgen2Path,
    string? BaseJitPath,
    string? DiffJitPath,
    List<string> BaseJitOption,
    List<string> DiffJitOption,
    bool PublishOnly,
    string? Modules,
    string? V8Path,
    string? SpmiLocation);

/// <summary>
/// wasm-native-corpus: compiles the Crossgen2 inputs of Browser SuperPMI collections with a base and a diff Wasm JIT
/// (or reuses such a pair of module sets), then has V8 compile each module eagerly with each tier and compares the
/// x64 code of all uniquely named functions.
/// </summary>
internal static class WasmNativeCorpus
{
    private static readonly string[] s_countFields = ["selected", "matched", "changed", "base_bytes", "diff_bytes", "base_only", "diff_only", "ambiguous", "missing_dumps"];
    private const int CorpusProcessTimeout = 30 * 60;

    // Concurrent heap traces can interrupt disassembly lines on stdout.
    public static readonly List<string> EagerFlags =
        [.. WasmNative.CommonV8Flags.Where(flag => flag != "--wasm-lazy-compilation"),
         "--no-wasm-lazy-compilation", "--print-wasm-code", "--trace-wasm-native-heap", "--single-threaded"];

    private static readonly string[] s_sides = ["base", "diff"];

    private static Counts NewCounts() => s_countFields.Aggregate(new Counts(), (counts, field) =>
    {
        counts[field] = 0;
        return counts;
    });

    private static void Add(Counts totals, Counts summary)
    {
        foreach ((string key, long value) in summary)
        {
            totals[key] = totals.GetValueOrDefault(key) + value;
        }
    }

    private static JsonObject ToJson(Counts counts) => new(counts.Select(pair => KeyValuePair.Create(pair.Key, (JsonNode?)pair.Value)));

    /// <summary>The "base" or "diff" entry of a module in modules.json.</summary>
    private static JsonObject Side(JsonNode? entry, string side) =>
        WasmNative.Property(entry, side) as JsonObject ?? throw new InvalidDataException($"Expected a JSON object for \"{side}\"");

    public static int Compare(WasmNativeCorpusSettings args, string repo)
    {
        string? output = null;
        JsonArray commands = [];
        try
        {
            WasmNative.RequireWindowsX64("wasm-native-corpus");
            string?[] buildInputs = [args.Crossgen2Path, args.Crossgen2ReferenceDirectory, args.BaseJitPath, args.DiffJitPath];
            if (args.Modules is not null)
            {
                if (buildInputs.Any(input => input is not null) || args.CollectionPartition.Count != 0 || args.Crossgen2Composite || args.PublishOnly
                    || args.BaseJitOption.Count != 0 || args.DiffJitOption.Count != 0)
                {
                    throw new ComparisonError("-modules cannot be combined with Crossgen2 inputs or options");
                }
            }
            else if (buildInputs.Any(input => input is null) || args.CollectionPartition.Count == 0)
            {
                throw new ComparisonError("Preparing modules requires Crossgen2, both JITs, references and at least one collection partition");
            }

            string? v8Path = args.V8Path;
            if (!args.PublishOnly)
            {
                if (v8Path is null || !Path.GetExtension(v8Path).Equals(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(v8Path))
                {
                    throw new ComparisonError("-v8_path must point to a native d8 executable");
                }

                v8Path = Path.GetFullPath(v8Path);
            }

            output = WasmNative.MakeOutputDirectory(WasmNative.OutputRoot(args.SpmiLocation, repo), "wasm-native-corpus.");
            Console.WriteLine($"Browser Wasm native corpus output: {output}");
            if (args.Modules is null)
            {
                Prepare(args, output, commands);
            }

            string snapshot = args.Modules is not null ? Path.GetFullPath(args.Modules) : output;
            JsonObject manifest = WasmNative.ReadJsonObject(Path.Combine(snapshot, "modules.json"));
            if (!WasmNative.IsSchemaVersion1(manifest) || WasmNative.Property(manifest, "modules") is not JsonArray { Count: > 0 } entries)
            {
                throw new ComparisonError($"Unsupported or empty corpus snapshot: {snapshot}");
            }

            if (args.PublishOnly)
            {
                return entries.Any(entry => s_sides.Any(side => Side(entry, side).ContainsKey("error"))) ? 1 : 0;
            }

            string version = WasmNative.Invoke([v8Path!, "--version"], output, Path.Combine(output, "v8-version.log"), commands)!.Trim();
            if (version != "V8 version 16.0.141")
            {
                throw new ComparisonError($"The corpus comparison requires pinned V8 16.0.141, found {version}");
            }

            OrderedDictionary<string, Counts> totals = new(WasmNative.TierNames.Select(tier => KeyValuePair.Create(tier, NewCounts())));
            JsonArray results = [];
            int failedModules = 0;
            for (int ordinal = 0; ordinal < entries.Count; ordinal++)
            {
                JsonNode? entry = entries[ordinal];
                string? id = WasmNative.String(entry, "id"), name = WasmNative.String(entry, "name");
                if (id != ordinal.ToString(CultureInfo.InvariantCulture) || string.IsNullOrEmpty(name) || Path.GetFileName(name) != name || name.Contains(':'))
                {
                    throw new ComparisonError($"Invalid module selector in {snapshot}: {id}/{name}");
                }

                JsonObject stagesResult = [];
                JsonObject result = new()
                {
                    ["id"] = id, ["name"] = name, ["partition"] = WasmNative.Property(entry, "partition")?.DeepClone(),
                    ["assemblies"] = WasmNative.Property(entry, "assemblies")?.DeepClone(), ["stages"] = stagesResult,
                };
                results.Add((JsonNode)result);
                JsonObject errors = [];
                foreach (string label in s_sides)
                {
                    if (Side(entry, label).TryGetPropertyValue("error", out JsonNode? error))
                    {
                        errors[label] = error?.DeepClone();
                    }
                }

                if (errors.Count != 0)
                {
                    result["errors"] = errors;
                    failedModules++;
                    continue;
                }

                string[] modules = [.. s_sides.Select(label => Path.Combine(snapshot, label, id, name + ".wasm"))];
                Dictionary<long, string>[] symbols;
                try
                {
                    symbols = [LoadSymbols(modules[0], Side(entry, "base")), LoadSymbols(modules[1], Side(entry, "diff"))];
                }
                catch (Exception e) when (WasmNativeDiffs.IsExpected(e))
                {
                    result["errors"] = new JsonObject { ["symbols"] = e.Message };
                    failedModules++;
                    Console.Error.WriteLine($"{name}: {e.Message}");
                    continue;
                }

                string directory = Path.Combine(output, "captures", id);
                Directory.CreateDirectory(directory);
                Console.WriteLine($"Comparing module {id}: {name}");
                foreach (string tier in WasmNative.TierNames)
                {
                    string modulePatch = Path.Combine(directory, $"{tier}.diff");
                    Counts summary;
                    try
                    {
                        using StreamWriter patch = new(modulePatch, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                        summary = CompareTier(v8Path!, directory, modules, symbols, tier, patch, commands);
                    }
                    catch (Exception e) when (e is not KeyNotFoundException && WasmNativeDiffs.IsExpected(e))
                    {
                        errors[tier] = e.Message;
                        Console.Error.WriteLine($"{name}, {tier}: {e.Message}");
                        continue;
                    }

                    Add(totals[tier], summary);
                    stagesResult[tier] = ToJson(summary);
                    if (summary["changed"] == 0)
                    {
                        File.Delete(modulePatch);
                    }
                }

                if (errors.Count != 0)
                {
                    result["errors"] = errors;
                    failedModules++;
                }
            }

            bool partial = failedModules > 0 || totals.Values.Any(data => data["selected"] != data["matched"]);
            bool changed = totals.Values.Any(data => data["changed"] != 0);
            foreach ((string tier, Counts data) in totals)
            {
                data["delta_bytes"] = data["diff_bytes"] - data["base_bytes"];
                Console.WriteLine($"{tier}: {data["matched"]}/{data["selected"]} matched, {data["changed"]} changed, "
                    + $"{WasmNative.FormatDelta(data["delta_bytes"])} bytes across matched bodies");
            }

            WasmNative.WriteJson(Path.Combine(output, "result.json"), new JsonObject
            {
                ["schema_version"] = 1,
                ["status"] = partial ? "partial" : changed ? "changed" : "unchanged",
                ["method"] = $"Compile-only corpus ({results.Count} module pairs)",
                ["v8"] = version,
                ["stages"] = new JsonObject(totals.Select(pair => KeyValuePair.Create(pair.Key, (JsonNode?)ToJson(pair.Value)))),
                ["modules"] = results,
                ["failed_modules"] = failedModules,
                ["eager_v8_flags"] = WasmNative.StringArray(EagerFlags),
            });
            if (partial)
            {
                Console.Error.WriteLine("Incomplete coverage; see result.json for unmatched or missing functions.");
                return 1;
            }

            return 0;
        }
        catch (Exception e) when (WasmNativeDiffs.IsExpected(e))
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

    /// <summary>The managed .dll/.exe files in a directory (not under an "aotsdk" directory), sorted by path.</summary>
    private static List<string> ManagedInputs(string directory, bool recursive)
    {
        IEnumerable<string> candidates = Directory.EnumerateFileSystemEntries(directory, "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);
        return [.. candidates.Order(StringComparer.Ordinal)
                             .Where(path => Path.GetExtension(path) is ".dll" or ".exe"
                                 && !Path.GetFileName(Path.GetDirectoryName(path)!).Equals("aotsdk", StringComparison.OrdinalIgnoreCase)
                                 && Assemblies.IsManagedAssembly(path))];
    }

    private static void Prepare(WasmNativeCorpusSettings args, string output, JsonArray commands)
    {
        string compiler = Path.GetFullPath(args.Crossgen2Path!), baseJit = Path.GetFullPath(args.BaseJitPath!), diffJit = Path.GetFullPath(args.DiffJitPath!);
        string references = Path.GetFullPath(args.Crossgen2ReferenceDirectory!);
        if (!File.Exists(compiler) || !File.Exists(baseJit) || !File.Exists(diffJit) || !Directory.Exists(references))
        {
            throw new ComparisonError("Crossgen2, both JITs and the reference directory must exist");
        }

        List<string> referenceAssemblies = ManagedInputs(references, false);
        if (referenceAssemblies.Count == 0)
        {
            throw new ComparisonError($"No managed references in {references}");
        }

        JsonArray modules = [];
        JsonObject manifest = new()
        {
            ["schema_version"] = 1,
            ["compiler_sha256"] = WasmNative.Sha256(compiler),
            ["modules"] = modules,
            ["jit_sha256"] = new JsonObject { ["base"] = WasmNative.Sha256(baseJit), ["diff"] = WasmNative.Sha256(diffJit) },
        };
        for (int partitionNumber = 0; partitionNumber < args.CollectionPartition.Count; partitionNumber++)
        {
            string partition = Path.GetFullPath(args.CollectionPartition[partitionNumber]);
            List<string> inputs = ManagedInputs(partition, true);
            if (inputs.Count == 0)
            {
                throw new ComparisonError($"No managed inputs in collection partition {partition}");
            }

            if (args.Crossgen2Composite && inputs.Select(Assemblies.GetSimpleName).Distinct().Count() != inputs.Count)
            {
                throw new ComparisonError($"Duplicate assembly simple names in composite partition {partition}");
            }

            List<List<string>> groups = args.Crossgen2Composite ? [inputs] : [.. inputs.Select(path => new List<string> { path })];
            foreach (List<string> group in groups)
            {
                string moduleId = modules.Count.ToString(CultureInfo.InvariantCulture);
                string name = args.Crossgen2Composite ? "composite" : Path.GetFileNameWithoutExtension(group[0]);
                JsonObject entry = new()
                {
                    ["id"] = moduleId, ["name"] = name, ["partition"] = partitionNumber,
                    ["assemblies"] = WasmNative.StringArray(group.Select(path => Path.GetRelativePath(partition, path))),
                };
                foreach ((string side, string jit) in new[] { ("base", baseJit), ("diff", diffJit) })
                {
                    string directory = Path.Combine(output, side, moduleId);
                    if (Directory.Exists(directory))
                    {
                        throw new IOException($"Directory already exists: {directory}");
                    }

                    Directory.CreateDirectory(directory);
                    string module = Path.Combine(directory, name + ".wasm");
                    List<string> options = WasmNative.NormalizeJitOptions(side == "base" ? args.BaseJitOption : args.DiffJitOption);
                    string rsp = Path.Combine(directory, "crossgen2.rsp");
                    List<string> arguments = Assemblies.Crossgen2CollectionArgs(group, references, args.Crossgen2Composite ? referenceAssemblies : null, true);
                    arguments.AddRange([$"-o:{module}", $"--jitpath:{jit}", "--targetarch:wasm", "--targetos:browser",
                                        "--obj-format:wasm", "--parallelism:1", "--wasm-debug-info=all",
                                        "--codegenopt:EnableExtraSuperPmiQueries=1", "--codegenopt:TieredCompilation=0"]);
                    arguments.AddRange(options.Select(option => $"--codegenopt:{option}"));
                    File.WriteAllText(rsp, string.Join("\n", arguments) + "\n");
                    try
                    {
                        WasmNative.Invoke([compiler, "@" + rsp], directory, Path.Combine(directory, "crossgen2.log"), commands,
                                          readOutput: false, timeout: CorpusProcessTimeout);
                        // The other composite outputs are WebCIL forwarding stubs, not compiled assemblies.
                        entry[side] = new JsonObject { ["module_sha256"] = WasmNative.Sha256(module), ["symbols_sha256"] = WasmNative.Sha256(Path.ChangeExtension(module, ".symbols")) };
                    }
                    catch (Exception e) when (e is ComparisonError or IOException or UnauthorizedAccessException or Win32Exception)
                    {
                        entry[side] = new JsonObject { ["error"] = e.Message };
                        Console.Error.WriteLine($"{side}: {name}: {e.Message}");
                    }
                }

                modules.Add((JsonNode)entry);
            }
        }

        WasmNative.WriteJson(Path.Combine(output, "modules.json"), manifest);
    }

    private static Dictionary<long, string> LoadSymbols(string module, JsonObject hashes)
    {
        string symbols = Path.ChangeExtension(module, ".symbols");
        if (WasmNative.Sha256(module) != WasmNative.String(hashes, "module_sha256") || WasmNative.Sha256(symbols) != WasmNative.String(hashes, "symbols_sha256"))
        {
            throw new ComparisonError($"Module or symbol map hash mismatch: {module}");
        }

        Dictionary<long, string> result = [];
        foreach (string line in File.ReadLines(symbols))
        {
            int separator = line.IndexOf(':');
            if (separator < 0 || separator == line.Length - 1
                || !long.TryParse(line.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out long index)
                || !result.TryAdd(index, line[(separator + 1)..]))
            {
                throw new ComparisonError($"Invalid or duplicate function index in {symbols}: {line}");
            }
        }

        if (result.Count == 0)
        {
            throw new ComparisonError($"Empty symbol map: {symbols}");
        }

        return result;
    }

    private static Counts CompareTier(string v8Path, string directory, string[] modules, Dictionary<long, string>[] symbols, string tier, TextWriter patch, JsonArray commands)
    {
        Counts totals = NewCounts();
        Dictionary<string, int>[] names = [.. symbols.Select(side => side.Values.GroupBy(name => name).ToDictionary(group => group.Key, group => group.Count()))];
        Dictionary<string, long>[] functions = [.. symbols.Select((side, i) => side.Where(pair => names[i][pair.Value] == 1).ToDictionary(pair => pair.Value, pair => pair.Key))];
        List<string> logs = [];
        List<List<LibraryRange>> ranges = [];
        List<Dictionary<long, (long Start, long Length)>> offsets = [];
        List<Func<ulong, string>> jumpTargets = [];
        for (int i = 0; i < s_sides.Length; i++)
        {
            string log = Path.Combine(directory, $"{s_sides[i]}-{tier}.log");
            string codeLog = Path.Combine(directory, $"{s_sides[i]}-{tier}.v8.log");
            string script = $"new WebAssembly.Module(readbuffer(\"{JsonEncodedText.Encode(modules[i])}\"));";
            WasmNative.Invoke([v8Path, .. EagerFlags, .. WasmNative.TierFlags(tier), $"--logfile={codeLog}", "-e", script],
                              directory, log, commands, readOutput: false, timeout: CorpusProcessTimeout);
            logs.Add(log);
            ranges.Add(WasmNative.ReadLibraryRanges(codeLog));
            (Dictionary<long, (long Start, long Length)> index, Func<ulong, string> jumpTarget) = V8DumpIndex.IndexDumps(log, symbols[i], tier);
            offsets.Add(index);
            jumpTargets.Add(jumpTarget);
        }

        string capturesName = Path.GetFileName(directory);
        using (FileStream baseLog = File.OpenRead(logs[0]), diffLog = File.OpenRead(logs[1]))
        {
            foreach (string name in names[0].Keys.Union(names[1].Keys).Order(StringComparer.Ordinal))
            {
                int baseCount = names[0].GetValueOrDefault(name), diffCount = names[1].GetValueOrDefault(name);
                totals["selected"] += Math.Max(baseCount, diffCount);
                if (baseCount > 1 || diffCount > 1)
                {
                    totals["ambiguous"] += Math.Max(baseCount, diffCount);
                    continue;
                }

                if (!functions[1].TryGetValue(name, out long b))
                {
                    totals["base_only"]++;
                    continue;
                }

                if (!functions[0].TryGetValue(name, out long a))
                {
                    totals["diff_only"]++;
                    continue;
                }

                if (!offsets[0].ContainsKey(a) || !offsets[1].ContainsKey(b))
                {
                    totals["missing_dumps"]++;
                    continue;
                }

                (long aSize, string aCode) = V8DumpIndex.ReadDump(baseLog, offsets[0], a, tier, ranges[0], jumpTargets[0]);
                (long bSize, string bCode) = V8DumpIndex.ReadDump(diffLog, offsets[1], b, tier, ranges[1], jumpTargets[1]);
                totals["matched"]++;
                totals["base_bytes"] += aSize;
                totals["diff_bytes"] += bSize;
                if (aSize != bSize || aCode != bCode)
                {
                    totals["changed"]++;
                    List<string> before = [$"Instruction bytes: {aSize}", .. aCode.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n')];
                    List<string> after = [$"Instruction bytes: {bSize}", .. bCode.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n')];
                    foreach (string line in UnifiedDiff.Generate(before, after, $"base/{capturesName}/{name}", $"diff/{capturesName}/{name}"))
                    {
                        patch.Write(line);
                        patch.Write('\n');
                    }
                }
            }
        }

        if (totals["missing_dumps"] == 0)
        {
            foreach (string log in logs)
            {
                File.Delete(log);
                File.Delete(Path.ChangeExtension(log, ".v8.log"));
            }
        }

        return totals;
    }
}
