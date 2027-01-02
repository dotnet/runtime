// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.CommandLine;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace ILLink.UnsafeMigration
{
    /// <summary>
    /// Migrates a project to the updated memory safety rules (unsafe-v2): loads every target framework once, runs the
    /// migration fixers in memory until they converge, and writes the result to disk.
    /// See https://github.com/dotnet/runtime/issues/131451 for the workflow.
    /// </summary>
    internal static class Program
    {
        private sealed record Options(string ProjectPath, string[] Frameworks, string Configuration, bool RepairOnly, bool VerifyNoChanges, bool Verbose);

        private static Task<int> Main(string[] args)
        {
            Argument<FileInfo> project = new Argument<FileInfo>("project")
            {
                Description = "The project to migrate. Enroll it first (MemorySafetyRulesVersion=2, for net11.0 and later only) and build it so its references exist.",
            }.AcceptExistingOnly();
            Option<string[]> frameworks = new("--framework", "-f") { Description = "Target framework to migrate; repeatable. Default: all of the project's (those on the legacy rules are only repaired)." };
            Option<string> configuration = new("--configuration", "-c") { Description = "Configuration of the built references.", DefaultValueFactory = _ => "Release" };
            Option<bool> repairOnly = new("--repair-only") { Description = "Only add unsafe contexts where code no longer compiles, e.g. in another consumer of shared files a migration edited." };
            Option<bool> verifyNoChanges = new("--verify-no-changes") { Description = "Don't write; exit with 2 if the migration would change files." };
            Option<bool> verbose = new("--verbose", "-v") { Description = "Print design-time build timings." };

            RootCommand command = new("Migrates a project to the updated memory safety rules (unsafe-v2) with the ILLink migration code fixers.")
            {
                project, frameworks, configuration, repairOnly, verifyNoChanges, verbose,
            };
            command.SetAction(async (result, cancellationToken) =>
            {
                Options options = new(
                    result.GetValue(project)!.FullName,
                    result.GetValue(frameworks) ?? [],
                    result.GetValue(configuration)!,
                    result.GetValue(repairOnly),
                    result.GetValue(verifyNoChanges),
                    result.GetValue(verbose));
                try
                {
                    return await RunAsync(options, cancellationToken).ConfigureAwait(false);
                }
                catch (MigrationException ex)
                {
                    Console.Error.WriteLine($"error: {ex.Message}");
                    return 1;
                }
            });

            return command.Parse(args).InvokeAsync();
        }

        private static async Task<int> RunAsync(Options options, CancellationToken cancellationToken)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            Dictionary<string, string> properties = new(StringComparer.OrdinalIgnoreCase)
            {
                ["Configuration"] = options.Configuration,
                // The migration analyzers and fixers are only compiled outside Release.
                ["ToolsConfiguration"] = "Debug",
                ["EnableUnsafeMigrationAnalyzers"] = "true",
            };

            Console.WriteLine($"Loading {options.ProjectPath}");
            using LoadedProject loaded = await ProjectLoader.LoadAsync(options.ProjectPath, options.Frameworks, properties, options.Verbose, cancellationToken).ConfigureAwait(false);
            Solution solution = loaded.Workspace.CurrentSolution;
            Console.WriteLine($"Loaded {string.Join(", ", loaded.Targets.Select(t => t.Framework))} in {stopwatch.Elapsed.TotalSeconds:F1}s");

            ImmutableArray<TargetProject> targets = options.RepairOnly
                ? [.. loaded.Targets.Select(static t => t with { RepairOnly = true })]
                : OrderTargets(solution, loaded.Targets);
            if (targets.Any(t => solution.GetProject(t.Id)!.CompilationOptions is CSharpCompilationOptions { AllowUnsafe: false }))
                Console.WriteLine("warning: the project doesn't set AllowUnsafeBlocks: the fixers can't add unsafe contexts or safe/unsafe modifiers.");

            // Only the contract steps skip these files, and a repair runs none.
            ImmutableHashSet<string> repairOnlyFiles = options.RepairOnly ? [] : await ProjectLoader.GetFilesOfEnrolledOwnersAsync(
                options.ProjectPath,
                FindRepoRoot(Path.GetDirectoryName(options.ProjectPath)!) is { } repoRoot ? repoRoot + Path.DirectorySeparatorChar : null,
                solution.Projects.SelectMany(static p => p.Documents).Select(static d => d.FilePath).OfType<string>(),
                properties,
                cancellationToken).ConfigureAwait(false);
            if (!repairOnlyFiles.IsEmpty)
                Console.WriteLine($"{repairOnlyFiles.Count} file(s) owned by projects on the updated rules: only repairing them.");

            (Solution migrated, ImmutableArray<string> unfixed) = await new Migrator(solution, targets, repairOnlyFiles, Console.Out).RunAsync(cancellationToken).ConfigureAwait(false);

            List<(string Path, SourceText Text)> changedFiles = await GetChangedFilesAsync(solution, migrated, cancellationToken).ConfigureAwait(false);
            Console.WriteLine($"{changedFiles.Count} file(s) {(options.VerifyNoChanges ? "would change" : "changed")} in {stopwatch.Elapsed.TotalSeconds:F1}s");
            if (options.VerifyNoChanges)
            {
                foreach ((string path, _) in changedFiles)
                    Console.WriteLine($"  {path}");
            }
            else
            {
                // Keep each file's encoding, including whether it has a BOM.
                foreach ((string path, SourceText text) in changedFiles)
                    File.WriteAllText(path, text.ToString(), text.Encoding ?? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

                ReportSharedFiles(options.ProjectPath, changedFiles.Select(f => f.Path));
            }

            // The partial migration is still written: what's left needs a human (or a new fixer).
            if (unfixed is not [])
            {
                Console.Error.WriteLine($"error: {unfixed.Length} error(s) left that no fixer handles:");
                foreach (string error in unfixed)
                    Console.Error.WriteLine($"  {error}");
                return 1;
            }
            return options.VerifyNoChanges && changedFiles is not [] ? 2 : 0;
        }

        /// <summary>
        /// Orders the target frameworks to migrate: the enrolled ones first, then those still on the legacy rules. A legacy
        /// target framework is only repaired: unsafe contexts are added where code it shares with an enrolled one no longer
        /// compiles (e.g. a member that lost its legacy <c>unsafe</c> modifier). Its other code, like polyfills compiled
        /// against unannotated reference assemblies, is left alone.
        /// </summary>
        private static ImmutableArray<TargetProject> OrderTargets(Solution solution, ImmutableArray<TargetProject> loaded)
        {
            ImmutableArray<TargetProject> legacy = [.. loaded.Where(t => !UsesUpdatedMemorySafetyRules(solution.GetProject(t.Id)!)).Select(static t => t with { RepairOnly = true })];
            if (legacy is not [])
                Console.WriteLine($"{string.Join(", ", legacy.Select(t => t.Framework))}: legacy memory safety rules, only repairing code shared with enrolled target frameworks.");

            return [.. loaded.Where(t => UsesUpdatedMemorySafetyRules(solution.GetProject(t.Id)!)), .. legacy];
        }

        // CSharpCompilationOptions.MemorySafetyRulesVersion is experimental.
#pragma warning disable RSEXPERIMENTAL006
        private static bool UsesUpdatedMemorySafetyRules(Project project) =>
            project.CompilationOptions is CSharpCompilationOptions { MemorySafetyRulesVersion: >= MemorySafetyRulesVersion.Version2 };
#pragma warning restore RSEXPERIMENTAL006

        // Every target framework has its own (linked) copy of a file, all with the same text: write each file once.
        private static async Task<List<(string Path, SourceText Text)>> GetChangedFilesAsync(Solution original, Solution migrated, CancellationToken cancellationToken)
        {
            IEnumerable<Document> documents = (await Migrator.GetChangedDocumentsAsync(original, migrated, cancellationToken).ConfigureAwait(false))
                .Select(id => migrated.GetDocument(id)!)
                .Where(document => document.FilePath is not null)
                .DistinctBy(document => document.FilePath, StringComparer.OrdinalIgnoreCase)
                .OrderBy(document => document.FilePath, StringComparer.OrdinalIgnoreCase);

            List<(string Path, SourceText Text)> files = [];
            foreach (Document document in documents)
                files.Add((document.FilePath!, await document.GetTextAsync(cancellationToken).ConfigureAwait(false)));
            return files;
        }

        /// <summary>
        /// Files outside the project directory (Common, CoreLib shared sources, ...) are compiled into other assemblies
        /// under other #if branches, the legacy rules, or without AllowUnsafeBlocks: list them with their consumers.
        /// </summary>
        private static void ReportSharedFiles(string projectPath, IEnumerable<string> changedFiles)
        {
            string projectDir = Path.GetDirectoryName(projectPath)! + Path.DirectorySeparatorChar;
            List<string> shared = [.. changedFiles.Where(f => !f.StartsWith(projectDir, StringComparison.OrdinalIgnoreCase))];
            if (shared is [] || FindRepoRoot(projectDir) is not { } repoRoot)
                return;

            string[] patterns = ["*.csproj", "*.projitems", "*.props", "*.targets"];
            Dictionary<string, string> projectFiles = patterns
                .SelectMany(pattern => Directory.EnumerateFiles(Path.Combine(repoRoot, "src"), pattern, SearchOption.AllDirectories))
                .Where(f => !string.Equals(f, projectPath, StringComparison.OrdinalIgnoreCase))
                .ToDictionary(f => f, File.ReadAllText);

            Console.WriteLine("warning: edited files outside the project directory; build their other consumers:");
            foreach (string file in shared)
            {
                Console.WriteLine($"warning:   {file}");

                // Consumers include a shared file as "...\<directory>\<file>".
                string fileName = Path.GetFileName(file) + "\"";
                string reference = @"[\\/]" + Regex.Escape(Path.GetFileName(Path.GetDirectoryName(file))!) + @"[\\/]" + Regex.Escape(fileName);
                foreach ((string consumer, string text) in projectFiles)
                {
                    if (text.Contains(fileName, StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(text, reference))
                    {
                        string note = text.Contains("<AllowUnsafeBlocks>true", StringComparison.Ordinal) ? "" : " (no AllowUnsafeBlocks in project file)";
                        Console.WriteLine($"warning:     {consumer}{note}");
                    }
                }
            }
        }

        private static string? FindRepoRoot(string start)
        {
            for (DirectoryInfo? dir = new(start); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "eng", "memorySafetyRules.targets")))
                    return dir.FullName;
            }
            return null;
        }
    }

    /// <summary>A migration failure to report without a stack trace.</summary>
    internal sealed class MigrationException(string message) : Exception(message);
}
