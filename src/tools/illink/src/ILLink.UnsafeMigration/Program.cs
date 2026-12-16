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
        private sealed record Options(string ProjectPath, string[] Frameworks, string Configuration, int MaxRounds, bool VerifyNoChanges, bool Verbose);

        private static Task<int> Main(string[] args)
        {
            Argument<FileInfo> project = new Argument<FileInfo>("project")
            {
                Description = "The project to migrate. Enroll it first (MemorySafetyRulesVersion=2, for net11.0 and later only) and build it so its references exist.",
            }.AcceptExistingOnly();
            Option<string[]> frameworks = new("--framework", "-f") { Description = "Target framework to migrate; repeatable. Default: the enrolled ones (MemorySafetyRulesVersion=2)." };
            Option<string> configuration = new("--configuration", "-c") { Description = "Configuration of the built references.", DefaultValueFactory = _ => "Release" };
            Option<int> maxRounds = new("--max-rounds") { Description = "Rounds per target framework before giving up.", DefaultValueFactory = _ => 3 };
            Option<bool> verifyNoChanges = new("--verify-no-changes") { Description = "Don't write; exit with 2 if the migration would change files." };
            Option<bool> verbose = new("--verbose", "-v") { Description = "Print design-time build timings." };

            RootCommand command = new("Migrates a project to the updated memory safety rules (unsafe-v2) with the ILLink migration code fixers.")
            {
                project, frameworks, configuration, maxRounds, verifyNoChanges, verbose,
            };
            command.SetAction(async (result, cancellationToken) =>
            {
                Options options = new(
                    result.GetValue(project)!.FullName,
                    result.GetValue(frameworks) ?? [],
                    result.GetValue(configuration)!,
                    result.GetValue(maxRounds),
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

            ImmutableArray<TargetProject> targets = SelectTargets(solution, loaded.Targets, explicitlyRequested: options.Frameworks is not []);
            if (targets.Any(t => solution.GetProject(t.Id)!.CompilationOptions is CSharpCompilationOptions { AllowUnsafe: false }))
                Console.WriteLine("warning: the project doesn't set AllowUnsafeBlocks: the fixers can't add unsafe contexts or safe/unsafe modifiers.");

            (Solution migrated, ImmutableArray<string> unfixed) = await new Migrator(solution, targets, options.MaxRounds, Console.Out).RunAsync(cancellationToken).ConfigureAwait(false);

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
        /// The target frameworks to migrate. The fixers also run under the legacy rules (to repair code shared with enrolled
        /// target frameworks), so migrating a target framework that isn't enrolled would rewrite its downlevel-only code,
        /// e.g. polyfills compiled against unannotated reference assemblies. Unless requested, those are skipped.
        /// </summary>
        private static ImmutableArray<TargetProject> SelectTargets(Solution solution, ImmutableArray<TargetProject> loaded, bool explicitlyRequested)
        {
            ImmutableArray<TargetProject> legacy = [.. loaded.Where(t => !UsesUpdatedMemorySafetyRules(solution.GetProject(t.Id)!))];
            if (explicitlyRequested)
            {
                foreach (TargetProject target in legacy)
                    Console.WriteLine($"warning: {target.Framework} uses the legacy memory safety rules: its fixes only repair code shared with enrolled target frameworks.");
                return loaded;
            }

            if (legacy is not [])
                Console.WriteLine($"Skipping {string.Join(", ", legacy.Select(t => t.Framework))}: not enrolled (MemorySafetyRulesVersion < 2). Pass -f to migrate them anyway.");

            ImmutableArray<TargetProject> enrolled = [.. loaded.Except(legacy)];
            return enrolled is not [] ? enrolled : throw new MigrationException("No target framework is enrolled: set MemorySafetyRulesVersion to 2.");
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
