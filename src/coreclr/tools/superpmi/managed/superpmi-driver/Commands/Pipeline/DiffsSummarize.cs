// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SuperPmi.Driver;

/// <summary>
/// summarize-diffs: summarizes the per-partition JSON summaries into one .md per (diff type, target), consolidates
/// those into overall_&lt;N&gt;_&lt;type&gt;_summary_&lt;os&gt;_&lt;arch&gt;.md, prints it and uploads it as the build summary.
/// </summary>
internal static partial class DiffsSummarize
{
    private static readonly string[] s_validTypes = ["asmdiffs", "tpdiff", "metricdiff", "all"];

    internal sealed record Settings(string DiffSummaryDir, string Arch, string Platform, string Type, string SourceDirectory)
    {
        public bool DoAsmDiffs => Type is "asmdiffs" or "all";
        public bool DoTpDiff => Type is "tpdiff" or "all";
        public bool DoMetricDiff => Type is "metricdiff" or "all";

        public static Settings Create(string diffSummaryDir, string arch, string platform, string type, string sourceDirectory)
        {
            CoreclrSettings coreclr = CoreclrSettings.Create(arch: arch, defaultBuildType: "Checked");
            PipelineUtil.RequireDirectory(diffSummaryDir, "diff_summary_dir doesn't exist");
            if (Array.IndexOf(s_validTypes, type) < 0)
            {
                throw new SpmiException($"Invalid type \"{type}\"");
            }

            PipelineUtil.RequireDirectory(sourceDirectory, "source_directory doesn't exist");
            return new Settings(diffSummaryDir, coreclr.Arch, platform.ToLowerInvariant(), type, sourceDirectory);
        }
    }

    [GeneratedRegex(@"superpmi_(.*)_summary_(.*)-(.*)-(\d+)\.json")]
    private static partial Regex PartitionSummaryRegex();

    [GeneratedRegex(@"^superpmi_(tpdiff|asmdiffs|metricdiff)_summary_([^_]+)_([^_]+)\.md$")]
    private static partial Regex TargetSummaryRegex();

    public static int Run(Settings settings)
    {
        string diffSummaryDir = settings.DiffSummaryDir;

        // First summarize the partitions' .json files into a .md for each (diff type, target os, target arch).
        Dictionary<(string DiffType, string TargetOs, string TargetArch), List<string>> perDiffTarget = [];
        List<(string DiffType, string TargetOs, string TargetArch)> order = [];
        foreach ((string directory, IEnumerable<string> fileNames) in Walk(diffSummaryDir))
        {
            foreach (string fileName in fileNames)
            {
                Match match = PartitionSummaryRegex().Match(fileName);
                if (!match.Success)
                {
                    continue;
                }

                (string, string, string) key = (match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value);
                if (!perDiffTarget.TryGetValue(key, out List<string>? jsonFiles))
                {
                    perDiffTarget[key] = jsonFiles = [];
                    order.Add(key);
                }

                jsonFiles.Add(Path.Combine(directory, fileName));
            }
        }

        foreach ((string diffType, string targetOs, string targetArch) in order)
        {
            string outputPath = Path.Combine(diffSummaryDir, $"superpmi_{diffType}_summary_{targetOs}_{targetArch}.md");
            List<string> command = Driver.Command("summarize",
            [
                "-summary_type", diffType,
                "-output_long_summary_path", outputPath,
                "-summaries",
                .. perDiffTarget[(diffType, targetOs, targetArch)],
            ]);
            Console.WriteLine($"Invoking {string.Join(" ", command)}");
            CommandResult result = ProcessRunner.RunCommand(command, settings.SourceDirectory);
            if (result.ExitCode != 0)
            {
                Console.WriteLine($"'{command[0]}' failed with '{result.ExitCode}'");
                return result.ExitCode;
            }
        }

        // Consolidate the superpmi_<type>_summary_<os>_<arch>.md files into overall_<N>_<type>_summary_<os>_<arch>.md
        // (not "superpmi_*.md", so it isn't consolidated into itself). The numeric prefix sorts the tabs on the AzDO
        // Extensions page: asmdiffs, tpdiff, then metricdiff. This runs per job, so e.g. the Windows x64 and x86
        // diffs end up in separate files.
        string typeSortPrefix = settings.Type switch
        {
            "asmdiffs" => "1",
            "tpdiff" => "2",
            "metricdiff" => "3",
            _ => "0",
        };
        string finalMdPath = Path.Combine(diffSummaryDir, $"overall_{typeSortPrefix}_{settings.Type}_summary_{settings.Platform}_{settings.Arch}.md");
        Console.WriteLine($"Consolidating final {finalMdPath}");
        using (StreamWriter writer = new(finalMdPath, append: true))
        {
            writer.NewLine = "\n";
            if (settings.DoAsmDiffs)
            {
                writer.Write($"# ASM diffs generated on {settings.Platform} {settings.Arch}\n\n");
                if (!AppendDiffFiles(writer, diffSummaryDir, "superpmi_asmdiffs"))
                {
                    writer.Write("No asmdiffs found\n");
                }
            }

            if (settings.DoTpDiff)
            {
                writer.Write($"# Throughput impact on {settings.Platform} {settings.Arch}\n\n");
                writer.Write("The following shows the impact on throughput in terms of number of instructions executed inside the JIT. " +
                             "Negative percentages/lower numbers are better.\n\n");
                if (!AppendDiffFiles(writer, diffSummaryDir, "superpmi_tpdiff"))
                {
                    writer.Write("No throughput diffs found\n");
                }
            }

            if (settings.DoMetricDiff)
            {
                writer.Write($"# JIT metric diffs on {settings.Platform} {settings.Arch}\n\n");
                writer.Write("The following shows the impact on JIT metrics.\n\n");
                if (!AppendDiffFiles(writer, diffSummaryDir, "superpmi_metricdiff"))
                {
                    writer.Write("No metric diffs found\n");
                }
            }
        }

        string consolidated = ReadNormalized(finalMdPath);
        Console.WriteLine(consolidated);

        Console.WriteLine("Coloring for AzDO...");
        List<string> newLines = ColorDiffBlocks(Py.SplitLines(consolidated));
        string text = string.Concat(newLines.Select(line => line + "\n"));
        File.WriteAllText(finalMdPath, text.Replace("\n", Environment.NewLine));

        Console.WriteLine($"##vso[task.uploadsummary]{finalMdPath}");
        return 0;
    }

    /// <summary>Appends each &lt;prefix&gt;*.md under the directory; returns whether any of them had diffs.</summary>
    private static bool AppendDiffFiles(StreamWriter writer, string diffSummaryDir, string prefix)
    {
        bool anyFound = false;
        foreach ((string directory, IEnumerable<string> fileNames) in Walk(diffSummaryDir))
        {
            foreach (string fileName in fileNames)
            {
                if (fileName.StartsWith(prefix, StringComparison.Ordinal) && fileName.EndsWith(".md", StringComparison.Ordinal)
                    && AppendDiffFile(writer, fileName, Path.Combine(directory, fileName)))
                {
                    anyFound = true;
                }
            }
        }

        return anyFound;
    }

    /// <summary>
    /// Appends one superpmi_&lt;type&gt;_summary_&lt;os&gt;_&lt;arch&gt;.md under an "## &lt;os&gt; &lt;arch&gt;" heading,
    /// unless it starts with "&lt;empty&gt;" (written by the Helix work item when there were no diffs). Returns
    /// whether it had diffs.
    /// </summary>
    private static bool AppendDiffFile(StreamWriter writer, string fileName, string fullFilePath)
    {
        Console.WriteLine($"Appending {fullFilePath}");

        string diffOs = "unknown";
        string diffArch = "unknown";
        Match match = TargetSummaryRegex().Match(fileName);
        if (match.Success)
        {
            diffOs = match.Groups[2].Value;
            diffArch = match.Groups[3].Value;
        }

        string contents = ReadNormalized(fullFilePath);
        if (contents.StartsWith("<empty>", StringComparison.Ordinal))
        {
            return false;
        }

        writer.Write($"## {diffOs} {diffArch}\n");
        writer.Write(contents);
        writer.Write("\n\n---\n\n");
        return true;
    }

    /// <summary>AzDO doesn't highlight fenced ```diff blocks, so they are rewritten as colored HTML.</summary>
    private static List<string> ColorDiffBlocks(List<string> lines)
    {
        bool insideDiff = false;
        List<string> diffLines = [];
        List<string> newLines = [];
        foreach (string line in lines)
        {
            if (line.StartsWith("```diff", StringComparison.Ordinal))
            {
                insideDiff = true;
                diffLines = [];
            }
            else if (insideDiff && line.StartsWith("```", StringComparison.Ordinal))
            {
                insideDiff = false;
                newLines.Add(HtmlColorDiff(diffLines));
            }
            else if (insideDiff)
            {
                diffLines.Add(HtmlEscape(line));
            }
            else
            {
                newLines.Add(line);
            }
        }

        return newLines;
    }

    private static string HtmlColorDiff(List<string> lines)
    {
        const string AdditionLineColor = "rgba(46,160,67,0.15)";
        const string DeletionLineColor = "rgba(248,81,73,0.15)";

        StringBuilder text = new("<pre><code>");
        StringBuilder? block = null;
        string? blockColor = null;

        void CommitBlock()
        {
            if (block is null)
            {
                return;
            }

            string style = blockColor is null ? "" : $" style=\"background-color:{blockColor}\"";
            text.Append($"<div{style}>").Append(block).Append("</div>");
        }

        foreach (string line in lines)
        {
            string? color = line.StartsWith('+') ? AdditionLineColor : line.StartsWith('-') ? DeletionLineColor : null;
            if (blockColor != color)
            {
                CommitBlock();
                blockColor = color;
                block = new StringBuilder(line);
            }
            else if (block is null)
            {
                block = new StringBuilder(line);
            }
            else
            {
                block.Append('\n').Append(line);
            }
        }

        CommitBlock();
        return text.Append("</code></pre>").ToString();
    }

    /// <summary>Escapes &amp;, &lt; and &gt; (html.escape with quote=False).</summary>
    private static string HtmlEscape(string line) =>
        line.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);

    /// <summary>Directories top-down from <paramref name="root"/>, each with its file names (sorted).</summary>
    private static IEnumerable<(string Directory, IEnumerable<string> FileNames)> Walk(string root)
    {
        yield return (root, Directory.GetFiles(root).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal));
        foreach (string subdirectory in Directory.GetDirectories(root).Order(StringComparer.Ordinal))
        {
            foreach ((string, IEnumerable<string>) entry in Walk(subdirectory))
            {
                yield return entry;
            }
        }
    }

    /// <summary>The file's text with "\r\n" and "\r" line endings read as "\n".</summary>
    private static string ReadNormalized(string path) =>
        File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
}
