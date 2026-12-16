// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace SuperPmi.Driver;

/// <summary>
/// Splits the diffs work into Helix work items: one partition JSON file per collection of each target, named
/// &lt;target_os&gt;-&lt;target_arch&gt;-&lt;index&gt;.json.
/// </summary>
internal static class DiffsPartitions
{
    private sealed record Collection(string TargetOs, string TargetArch, string Name, string Url);

    /// <summary>
    /// A target of the diffs. <paramref name="BlobArch"/> is the architecture directory in blob storage: wasm
    /// collections are uploaded under the host architecture (e.g. &lt;jit_ee_version&gt;/browser/x64/), but the
    /// partition records the real target architecture so the Helix work item picks the wasm JIT and uses --altjit.
    /// </summary>
    private sealed record Target(string TargetOs, string TargetArch, string BlobArch)
    {
        public List<Collection> Collections { get; } = [];
    }

    public static void Build(string partitionsDirectory, bool doAsmDiffs, bool targetWindows, string binPath, int hostBitness)
    {
        string mcsPath = Path.Combine(binPath, OperatingSystem.IsWindows() ? "mcs.exe" : "mcs");
        if (OperatingSystem.IsMacOS())
        {
            // The target is arm64 but the build machine is x64, so SuperPMI is built for x64, at a different path.
            mcsPath = Path.Combine(binPath, "..", "osx.x64.Checked", "mcs");
        }

        if (!File.Exists(mcsPath))
        {
            throw new SpmiException($"{mcsPath} not found");
        }

        string jitEeVersion = GetJitEeVersion(mcsPath);
        Console.WriteLine($"JIT-EE version determined to be {jitEeVersion}");

        string prefix = $"{SpmiStorage.CollectionsRootFolder}/{jitEeVersion}";
        string listUri = $"{SpmiStorage.SuperPmiContainerUri}?restype=container&comp=list&prefix={UrlQuote(prefix)}/";

        string contents;
        try
        {
            contents = Download.GetString(listUri);
        }
        catch (Exception)
        {
            throw new SpmiException($"Didn't find any collections using {listUri}");
        }

        List<Target> targets =
            !targetWindows && !doAsmDiffs ? [new("linux", "x64", "x64")]
            : hostBitness == 64 ?
            [
                new("windows", "x64", "x64"),
                new("windows", "arm64", "arm64"),
                new("linux", "x64", "x64"),
                new("linux", "arm64", "arm64"),
                new("osx", "arm64", "arm64"),
                new("browser", "wasm", "x64"),
            ]
            : [new("windows", "x86", "x86"), new("linux", "arm", "arm")];

        foreach (XElement blob in XDocument.Parse(contents).Descendants("Blob"))
        {
            string name = blob.Element("Name")?.Value ?? "";
            string nameWithoutZip = RemoveSuffix(name, ".zip");
            if (!nameWithoutZip.EndsWith(".mch", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (Target target in targets)
            {
                string namePrefix = $"{prefix}/{target.TargetOs}/{target.BlobArch}/";
                if (name.StartsWith(namePrefix, StringComparison.Ordinal))
                {
                    string url = blob.Element("Url")?.Value ?? $"{SpmiStorage.SuperPmiContainerUri}/{name}";
                    target.Collections.Add(new Collection(target.TargetOs, target.TargetArch, nameWithoutZip[namePrefix.Length..], url));
                }
            }
        }

        Directory.CreateDirectory(partitionsDirectory);

        foreach (Target target in targets)
        {
            int partitionIndex = 0;
            foreach (Collection collection in target.Collections.OrderBy(c => c.Name, StringComparer.Ordinal))
            {
                string partitionName = $"{target.TargetOs}-{target.TargetArch}-{partitionIndex}";
                Console.WriteLine($"Partition {partitionName}: {collection.Name}");
                partitionIndex++;
                File.WriteAllText(Path.Combine(partitionsDirectory, partitionName + ".json"), ToJson(collection));
            }
        }
    }

    private static string GetJitEeVersion(string mcsPath)
    {
        (int exitCode, string stdout) = ProcessRunner.RunForStdout([mcsPath, "-printJITEEVersion"]);
        if (exitCode != 0)
        {
            throw new SpmiException("Could not determine JIT-EE version");
        }

        return stdout.Trim().ToLowerInvariant();
    }

    /// <summary>The partition file read by the helix-diffs work item, formatted like Python's json.dumps.</summary>
    private static string ToJson(Collection collection) =>
        $"{{\"target_os\": {JsonString(collection.TargetOs)}, \"target_arch\": {JsonString(collection.TargetArch)}, " +
        $"\"col_name\": {JsonString(collection.Name)}, \"col_url\": {JsonString(collection.Url)}}}";

    private static string JsonString(string value)
    {
        StringBuilder builder = new(value.Length + 2);
        builder.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                case '\b': builder.Append("\\b"); break;
                case '\f': builder.Append("\\f"); break;
                case < ' ' or > '~': builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture)); break;
                default: builder.Append(c); break;
            }
        }

        return builder.Append('"').ToString();
    }

    /// <summary>Percent-encodes a URL path, keeping the '/' separators (urllib.parse.quote).</summary>
    private static string UrlQuote(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    private static string RemoveSuffix(string value, string suffix) =>
        value.EndsWith(suffix, StringComparison.Ordinal) ? value[..^suffix.Length] : value;
}
