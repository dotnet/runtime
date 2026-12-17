// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace SuperPmi.Driver;

/// <summary>An expected failure of a wasm comparison: reported as "Error: ..." and recorded in result.json.</summary>
internal sealed class ComparisonError(string message) : Exception(message);

/// <summary>A loaded image's address range in the d8 process (from V8's <c>shared-library</c> log events).</summary>
internal readonly record struct LibraryRange(ulong Start, ulong End, string Name);

/// <summary>Running V8 and capturing and normalizing its Wasm disassembly, shared by wasm-native-diffs and wasm-native-corpus.</summary>
internal static partial class WasmNative
{
    public const string Module = "WasmNativeDiffsFixture";
    public const string Method = "Program.Target(int)";
    public const string Symbol = Module + "_Program__Target";
    public const string Begin = "WASM_NATIVE_DIFFS_BEGIN";
    public const string Result = "WASM_NATIVE_DIFFS_RESULT=42";

    public static readonly string[] TierNames = ["Liftoff", "TurboFan"];

    public static readonly List<string> CommonV8Flags = ["--wasm-lazy-compilation", "--code-comments", "--log-code", "--prof-cpp", "--no-logfile-per-isolate"];

    public static string[] TierFlags(string tier) => tier switch
    {
        "Liftoff" => ["--liftoff-only"],
        "TurboFan" => ["--no-liftoff", "--no-wasm-tier-up"],
        _ => throw new ArgumentException($"Unknown tier {tier}", nameof(tier)),
    };

    /// <summary>The flags of each tier, as recorded in result.json.</summary>
    public static JsonObject TierFlagsJson() => new(TierNames.Select(tier => KeyValuePair.Create(tier, (JsonNode?)StringArray(TierFlags(tier)))));

    private static readonly JsonWriterOptions s_jsonOptions = new() { Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Writes an indented JSON file such as result.json, commands.json, publish.json or modules.json.</summary>
    public static void WriteJson(string path, JsonNode node)
    {
        using FileStream stream = File.Create(path);
        using (Utf8JsonWriter writer = new(stream, s_jsonOptions))
        {
            node.WriteTo(writer);
        }

        stream.Write("\n"u8);
    }

    public static JsonObject ReadJsonObject(string path) =>
        JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new InvalidDataException($"Expected a JSON object in {path}");

    /// <summary>The value of a property that must exist (but may be null).</summary>
    public static JsonNode? Property(JsonNode? node, string key) =>
        node is JsonObject obj && obj.TryGetPropertyValue(key, out JsonNode? value) ? value : throw new InvalidDataException($"Expected a JSON object with \"{key}\"");

    /// <summary>The string value of a property that must exist, or null if it isn't a string.</summary>
    public static string? String(JsonNode? node, string key) =>
        Property(node, key) is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    public static bool IsSchemaVersion1(JsonNode? node) =>
        node is JsonObject obj && obj.TryGetPropertyValue("schema_version", out JsonNode? value) && value is JsonValue version && version.TryGetValue(out int number) && number == 1;

    public static JsonArray StringArray(IEnumerable<string> values) => new([.. values.Select(value => (JsonNode?)value)]);

    [GeneratedRegex(@"\A(?:0x([0-9a-f]+)\s+([0-9a-f]+)\s+([0-9a-f]+)\s+(.+))\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NativeRow();

    [GeneratedRegex(@"^((?:j[a-z]+|call)\s+)([0-9a-f]{12,16})(\s|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AbsoluteBranch();

    [GeneratedRegex(@"\A(?:(REX\.W movq (r\w+),)([0-9a-f]{16}))\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Movabs();

    [GeneratedRegex(@"\s+<[+-]0x[0-9a-f]+>$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DisassemblerOffset();

    [GeneratedRegex(@"^\s*\[\s+- .*\bMacroAssembler::CallWasmCodePointer\(", RegexOptions.CultureInvariant)]
    private static partial Regex WasmTableComment();

    [GeneratedRegex(@"^Instructions \(size = (\d+)\)$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex InstructionSize();

    [GeneratedRegex(@"^0x([0-9a-f]+)\s+external reference\b", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ExternalReference();

    [GeneratedRegex(@"\A(?:[A-Za-z0-9_]+=[^;\r\n]+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex JitOption();

    public static string Sha256(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <summary>key#value becomes key=value; every option must be key=value without semicolons.</summary>
    public static List<string> NormalizeJitOptions(IEnumerable<string> options)
    {
        List<string> result = [.. options.Select(option => option.Contains('=') ? option : ReplaceFirst(option, "#", "="))];
        if (result.Any(option => !JitOption().IsMatch(option)))
        {
            throw new ComparisonError("JIT options must be key=value (or key#value), without semicolons");
        }

        return result;

        static string ReplaceFirst(string text, string oldValue, string newValue)
        {
            int index = text.IndexOf(oldValue, StringComparison.Ordinal);
            return index < 0 ? text : string.Concat(text.AsSpan(0, index), newValue, text.AsSpan(index + oldValue.Length));
        }
    }

    /// <summary>Fails unless the host is Windows x64, which is all the pinned d8 builds support.</summary>
    public static void RequireWindowsX64(string command)
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.OSArchitecture != Architecture.X64)
        {
            throw new ComparisonError($"{command} currently requires a Windows x64 host");
        }
    }

    /// <summary>-spmi_location, else SUPERPMI_CACHE_DIRECTORY, else artifacts/spmi in the repo; created if needed.</summary>
    public static string OutputRoot(string? spmiLocation, string repo)
    {
        string root = spmiLocation ?? Environment.GetEnvironmentVariable("SUPERPMI_CACHE_DIRECTORY") ?? Path.Combine(repo, "artifacts", "spmi");
        root = Path.GetFullPath(root.Length == 0 ? "." : root);
        Directory.CreateDirectory(root);
        return root;
    }

    /// <summary>Creates a new directory in <paramref name="root"/> named <paramref name="prefix"/> plus a random suffix.</summary>
    public static string MakeOutputDirectory(string root, string prefix)
    {
        const string Characters = "abcdefghijklmnopqrstuvwxyz0123456789_";
        while (true)
        {
            string path = Path.Combine(root, prefix + new string(Random.Shared.GetItems(Characters.AsSpan(), 8)));
            if (!Path.Exists(path))
            {
                Directory.CreateDirectory(path);
                return path;
            }
        }
    }

    /// <summary>
    /// Runs a command with stdout and stderr written to <paramref name="log"/>, recording it in <paramref name="commands"/>
    /// (commands.json), and returns the log's text if <paramref name="readOutput"/>.
    /// </summary>
    public static string? Invoke(
        IReadOnlyList<string> command,
        string cwd,
        string log,
        JsonArray commands,
        IReadOnlyDictionary<string, string>? environment = null,
        bool readOutput = true,
        int timeout = 300)
    {
        JsonObject record = new() { ["argv"] = StringArray(command), ["cwd"] = cwd, ["log"] = log };
        if (environment is { Count: > 0 })
        {
            record["environment"] = new JsonObject(environment.Select(pair => KeyValuePair.Create(pair.Key, (JsonNode?)pair.Value)));
        }

        commands.Add((JsonNode)record);

        int exitCode;
        using (FileStream stream = new(log, FileMode.Create, FileAccess.Write))
        {
            ProcessStartInfo startInfo = new(command[0])
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = cwd,
            };
            foreach (string argument in command.Skip(1))
            {
                startInfo.ArgumentList.Add(argument);
            }

            foreach ((string name, string value) in environment ?? new Dictionary<string, string>())
            {
                startInfo.Environment[name] = value;
            }

            using Process process = Process.Start(startInfo)!;
            object gate = new();
            Task Pump(Stream source) => Task.Run(async () =>
            {
                byte[] buffer = new byte[64 * 1024];
                int count;
                while ((count = await source.ReadAsync(buffer).ConfigureAwait(false)) > 0)
                {
                    lock (gate)
                    {
                        stream.Write(buffer, 0, count);
                    }
                }
            });
            Task[] pumps = [Pump(process.StandardOutput.BaseStream), Pump(process.StandardError.BaseStream)];
            if (!process.WaitForExit(TimeSpan.FromSeconds(timeout)))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }

                process.WaitForExit();
                Task.WaitAll(pumps);
                throw new ComparisonError($"{command[0]} timed out after {timeout} seconds; see {log}");
            }

            Task.WaitAll(pumps);
            exitCode = process.ExitCode;
        }

        if (exitCode != 0)
        {
            long reported = OperatingSystem.IsWindows() ? (uint)exitCode : exitCode;
            throw new ComparisonError($"{command[0]} exited with {reported}; see {log}");
        }

        return readOutput ? File.ReadAllText(log).Replace("\r\n", "\n", StringComparison.Ordinal) : null;
    }

    /// <summary>The address ranges of the images loaded into d8, from its <c>--prof-cpp</c> log.</summary>
    public static List<LibraryRange> ReadLibraryRanges(string path)
    {
        List<LibraryRange> ranges = [];
        foreach (string line in File.ReadLines(path).Where(line => line.StartsWith("shared-library,", StringComparison.Ordinal)))
        {
            List<string> fields = Csv.ParseLine(line);
            if (fields.Count != 5)
            {
                throw new ComparisonError($"Expected 5 fields in a shared-library event in {path}, found {fields.Count}");
            }

            // d8 runs on Windows, so the image is a Windows path.
            string name = fields[1][(fields[1].LastIndexOfAny(['\\', '/']) + 1)..];
            ranges.Add(new LibraryRange(ParseHex(fields[2]), ParseHex(fields[3]), name.ToLowerInvariant()));
        }

        if (ranges.Count == 0)
        {
            throw new ComparisonError($"No loaded-library address ranges in {path}");
        }

        return ranges;
    }

    /// <summary>Parses a hexadecimal number, with or without a "0x" prefix.</summary>
    public static ulong ParseHex(string text) => Convert.ToUInt64(text.Trim(), 16);

    /// <summary>A byte count delta with its sign, e.g. "+4", "-2" or "+0".</summary>
    public static string FormatDelta(long delta) => delta.ToString("+0;-0;+0", CultureInfo.InvariantCulture);

    private static string FormatOffset(long offset) => offset < 0 ? $"-0x{-offset:x}" : $"+0x{offset:x}";

    /// <summary>Finds and normalizes the fixture method's dump in a d8 run's output (between the managed markers).</summary>
    public static (long Size, string Code) ParseNative(string log, long index, string tier, IReadOnlyList<LibraryRange>? libraries = null)
    {
        List<string> lines = [.. log.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n')];
        int begin = lines.IndexOf(Begin), result = lines.IndexOf(Result);
        if (lines.Count(line => line == Begin) != 1 || lines.Count(line => line == Result) != 1 || begin >= result)
        {
            throw new ComparisonError("Missing or out-of-order managed execution markers");
        }

        List<int> starts = [.. Enumerable.Range(0, lines.Count).Where(i => lines[i] == $"name: {Symbol}")];
        if (starts.Count != 1)
        {
            throw new ComparisonError($"Expected one {Symbol} dump, found {starts.Count}");
        }

        int start = starts[0];
        if (!(begin < start && start < result))
        {
            throw new ComparisonError("Target dump did not occur on the first managed call");
        }

        int end = Enumerable.Range(start + 1, Math.Max(0, result - start - 1)).FirstOrDefault(i => lines[i].StartsWith("---", StringComparison.Ordinal), -1);
        if (end < 0 || lines[end] != "--- End code ---")
        {
            throw new ComparisonError("Truncated target dump");
        }

        return NormalizeNativeBlock(lines[start..end], index, tier, libraries ?? []);
    }

    /// <summary>
    /// Turns one V8 code dump (from its "name:" line) into "offset  encoding instruction" lines without the
    /// process-specific addresses: branches become body-relative, jump table calls and recognized helper and table
    /// addresses become symbolic. Returns V8's instruction size and the text.
    /// </summary>
    public static (long Size, string Code) NormalizeNativeBlock(IReadOnlyList<string> block, long index, string tier, IReadOnlyList<LibraryRange> libraries, Func<ulong, string>? jumpTarget = null)
    {
        if (block.Count < 2 || block[1] != $"index: {index}" || !block.Contains($"compiler: {tier}"))
        {
            throw new ComparisonError($"Expected function index {index} and tier {tier}");
        }

        string joined = string.Join("\n", block);
        List<string> sizes = [.. InstructionSize().Matches(joined).Select(match => match.Groups[1].Value)];
        HashSet<ulong> externalRefs = [.. ExternalReference().Matches(joined).Select(match => ParseHex(match.Groups[1].Value))];

        List<(string Address, string Offset, string Encoded, string Instruction, bool WasmTable)> rows = [];
        for (int i = 0; i < block.Count; i++)
        {
            Match row = NativeRow().Match(block[i]);
            if (row.Success)
            {
                // V8 can mistake an immediate for an address and print an offset into the code space.
                rows.Add((row.Groups[1].Value, row.Groups[2].Value, row.Groups[3].Value, DisassemblerOffset().Replace(row.Groups[4].Value, ""),
                          i > 0 && WasmTableComment().IsMatch(block[i - 1])));
            }
        }

        List<string> instructions = [];
        for (int i = 0; i < rows.Count; i++)
        {
            (string address, string offset, string encoded, string instruction, bool wasmTable) = rows[i];
            ulong bodyStart = ParseHex(address) - ParseHex(offset);
            Match branch = AbsoluteBranch().Match(instruction);
            if (branch.Success)
            {
                ulong target = ParseHex(branch.Groups[2].Value);
                if (jumpTarget is not null && instruction.EndsWith(" (jump table)", StringComparison.Ordinal) && encoded.Length == 10 && encoded[..2] is "e8" or "e9")
                {
                    instruction = $"{branch.Groups[1].Value}<{jumpTarget(target)}>";
                    encoded = encoded[..2] + "????????";
                }
                else
                {
                    instruction = $"{branch.Groups[1].Value}<body{FormatOffset(unchecked((long)(target - bodyStart)))}>{branch.Groups[3].Value}{instruction[(branch.Index + branch.Length)..]}";
                }
            }

            Match mov = Movabs().Match(instruction);
            if (mov.Success && encoded.Length == 20 && BinaryPrimitives.ReadUInt64LittleEndian(Convert.FromHexString(encoded[^16..])) == ParseHex(mov.Groups[3].Value))
            {
                ulong target = ParseHex(mov.Groups[3].Value);
                string? symbolicTarget = null;
                // The first instruction in V8's annotated x64 helper loads the process-wide table base.
                if (wasmTable && mov.Groups[2].Value == "r10")
                {
                    symbolicTarget = "wasm_code_pointer_table";
                }
                // Liftoff doesn't always record a relocation for loads immediately used by a register call.
                else if (externalRefs.Contains(ParseHex(address) + 2) || (i + 1 < rows.Count && rows[i + 1].Instruction == $"call {mov.Groups[2].Value}"))
                {
                    List<(string Name, ulong Rva)> imageTargets = [.. libraries.Where(range => range.Start <= target && target < range.End)
                                                                               .Select(range => (range.Name, target - range.Start)).Distinct()];
                    if (imageTargets.Count == 1)
                    {
                        symbolicTarget = $"{imageTargets[0].Name}+0x{imageTargets[0].Rva:x}";
                    }
                }

                if (symbolicTarget is not null)
                {
                    instruction = $"{mov.Groups[1].Value}<{symbolicTarget}>";
                    encoded = encoded[..^16] + "????????????????";
                }
            }

            instructions.Add($"{offset,5}  {encoded,-24} {instruction}");
        }

        if (sizes.Count != 1 || instructions.Count == 0)
        {
            throw new ComparisonError("Missing native disassembly or instruction size");
        }

        return (long.Parse(sizes[0], CultureInfo.InvariantCulture), string.Join("\n", instructions) + "\n");
    }

    private static (long Value, int Offset) ReadU32(ReadOnlySpan<byte> data, int offset)
    {
        long value = 0;
        for (int shift = 0; shift < 35; shift += 7)
        {
            if (offset >= data.Length)
            {
                throw new ComparisonError("Truncated Wasm unsigned LEB128");
            }

            byte b = data[offset++];
            value |= (long)(b & 127) << shift;
            if (b < 128 && value <= 0xffffffff)
            {
                return (value, offset);
            }
        }

        throw new ComparisonError("Invalid Wasm unsigned LEB128");
    }

    /// <summary>The encoded body (locals and code) of the function at <paramref name="index"/> in the code section.</summary>
    public static byte[] WasmBody(ReadOnlySpan<byte> data, long index)
    {
        if (!data.StartsWith("\0asm\x01\0\0\0"u8))
        {
            throw new ComparisonError("Expected a Wasm binary");
        }

        int offset = 8;
        while (offset < data.Length)
        {
            byte sectionId = data[offset];
            (long size, offset) = ReadU32(data, offset + 1);
            long end = offset + size;
            if (end > data.Length)
            {
                throw new ComparisonError("Truncated Wasm section");
            }

            if (sectionId == 10)
            {
                ReadOnlySpan<byte> code = data[offset..(int)end];
                (long count, int position) = ReadU32(code, 0);
                if (index >= count)
                {
                    throw new ComparisonError($"Wasm function index {index} is outside the code section");
                }

                int start = 0;
                for (long i = 0; i <= index; i++)
                {
                    (long length, position) = ReadU32(code, position);
                    start = position;
                    if (position + length > code.Length)
                    {
                        throw new ComparisonError("Truncated Wasm function body");
                    }

                    position += (int)length;
                }

                return code[start..position].ToArray();
            }

            offset = (int)end;
        }

        throw new ComparisonError("Missing Wasm code section");
    }
}
