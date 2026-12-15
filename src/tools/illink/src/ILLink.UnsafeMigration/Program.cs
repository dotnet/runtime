// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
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
    /// Migrates a project to the updated memory safety rules (unsafe-v2): loads it once with every target framework,
    /// runs the migration fixers in memory until they converge, and writes the result to disk.
    /// See https://github.com/dotnet/runtime/issues/131451 for the workflow.
    /// </summary>
    internal static class Program
    {
        private const string Usage = """
            Usage: ILLink.UnsafeMigration <project> [options]

            Enroll the project first (MemorySafetyRulesVersion=2) and build it once so its references exist.

            Options:
              -f, --framework <tfm>      Target framework to migrate; repeatable. Default: all of the project's.
              -c, --configuration <cfg>  Configuration of the built references. Default: Release.
              --max-rounds <n>           Rounds per target framework before giving up. Default: 3.
              --verify-no-changes        Don't write; exit with 2 if the migration would change files.
              -v, --verbose              Print design-time build timings.
            """;

        private static async Task<int> Main(string[] args)
        {
            string? projectPath = null;
            var frameworks = new List<string>();
            string configuration = "Release";
            int maxRounds = 3;
            bool verifyOnly = false;
            bool verbose = false;

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-f" or "--framework" when i + 1 < args.Length:
                        frameworks.Add(args[++i]);
                        break;
                    case "-c" or "--configuration" when i + 1 < args.Length:
                        configuration = args[++i];
                        break;
                    case "--max-rounds" when i + 1 < args.Length && int.TryParse(args[i + 1], out int rounds) && rounds > 0:
                        maxRounds = rounds;
                        i++;
                        break;
                    case "--verify-no-changes":
                        verifyOnly = true;
                        break;
                    case "-v" or "--verbose":
                        verbose = true;
                        break;
                    case "-h" or "--help" or "-?":
                        Console.WriteLine(Usage);
                        return 0;
                    default:
                        if (projectPath is null && !args[i].StartsWith('-'))
                        {
                            projectPath = args[i];
                            break;
                        }
                        Console.Error.WriteLine($"Unexpected argument '{args[i]}'.");
                        Console.Error.WriteLine(Usage);
                        return 1;
                }
            }

            if (projectPath is null || !File.Exists(projectPath))
            {
                Console.Error.WriteLine(projectPath is null ? Usage : $"Project '{projectPath}' doesn't exist.");
                return 1;
            }

            try
            {
                return await RunAsync(Path.GetFullPath(projectPath), frameworks, configuration, maxRounds, verifyOnly, verbose, CancellationToken.None);
            }
            catch (MigrationException ex)
            {
                Console.Error.WriteLine($"error: {ex.Message}");
                return 1;
            }
        }

        private static async Task<int> RunAsync(string projectPath, List<string> frameworks, string configuration, int maxRounds, bool verifyOnly, bool verbose, CancellationToken cancellationToken)
        {
            Stopwatch total = Stopwatch.StartNew();
            var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Configuration"] = configuration,
                // The migration analyzers and fixers are only compiled outside Release.
                ["ToolsConfiguration"] = "Debug",
                ["EnableUnsafeMigrationAnalyzers"] = "true",
            };

            Console.WriteLine($"Loading {projectPath}");
            (AdhocWorkspace workspace, List<ProjectId> projectIds) = await ProjectLoader.LoadAsync(projectPath, frameworks, properties, verbose, cancellationToken).ConfigureAwait(false);
            using (workspace)
            {
                return await MigrateAsync(workspace, projectPath, projectIds, maxRounds, verifyOnly, total, cancellationToken).ConfigureAwait(false);
            }
        }

        private static async Task<int> MigrateAsync(AdhocWorkspace workspace, string projectPath, List<ProjectId> projectIds, int maxRounds, bool verifyOnly, Stopwatch total, CancellationToken cancellationToken)
        {
            Solution solution = workspace.CurrentSolution;
            List<Project> projects = projectIds.Select(id => solution.GetProject(id)!).ToList();
            Console.WriteLine($"Loaded {string.Join(", ", projects.Select(GetTargetFramework))} in {total.Elapsed.TotalSeconds:F1}s");

            foreach (Project project in projects)
            {
                if (project.CompilationOptions is CSharpCompilationOptions { AllowUnsafe: false })
                    Console.WriteLine($"warning: {project.Name} doesn't set AllowUnsafeBlocks: the fixers can't add unsafe contexts or safe/unsafe modifiers.");
            }

            var migrator = new Migrator(solution, projects.Select(p => p.Id).ToImmutableArray(), maxRounds, Console.Out);
            Solution migrated = await migrator.RunAsync(cancellationToken).ConfigureAwait(false);

            List<(string Path, SourceText Text)> changedFiles = await GetChangedFilesAsync(solution, migrated, cancellationToken).ConfigureAwait(false);
            Console.WriteLine($"{changedFiles.Count} file(s) {(verifyOnly ? "would change" : "changed")} in {total.Elapsed.TotalSeconds:F1}s");
            if (verifyOnly)
            {
                foreach ((string path, _) in changedFiles)
                    Console.WriteLine($"  {path}");
                return changedFiles.Count == 0 ? 0 : 2;
            }

            foreach ((string path, SourceText text) in changedFiles)
            {
                using var writer = new StreamWriter(path, append: false, text.Encoding ?? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                text.Write(writer, cancellationToken);
            }

            ReportSharedFiles(projectPath, changedFiles.Select(f => f.Path));
            return 0;
        }

        // Multi-targeted projects load as one project per target framework, named "Name(tfm)".
        internal static string GetTargetFramework(Project project)
        {
            Match match = Regex.Match(project.Name, @"\(([^()]+)\)$");
            return match.Success ? match.Groups[1].Value : project.Name;
        }

        private static async Task<List<(string Path, SourceText Text)>> GetChangedFilesAsync(Solution original, Solution migrated, CancellationToken cancellationToken)
        {
            var files = new Dictionary<string, SourceText>(StringComparer.OrdinalIgnoreCase);
            foreach (DocumentId id in await Migrator.GetChangedDocumentsAsync(original, migrated, cancellationToken).ConfigureAwait(false))
            {
                Document document = migrated.GetDocument(id)!;
                if (document.FilePath is { } path)
                    files[path] = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
            }
            return files.Select(pair => (pair.Key, pair.Value)).OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// Files outside the project directory (Common, CoreLib shared sources, ...) are compiled into other assemblies
        /// under other #if branches, the legacy rules, or without AllowUnsafeBlocks: list them with their consumers.
        /// </summary>
        private static void ReportSharedFiles(string projectPath, IEnumerable<string> changedFiles)
        {
            string projectDir = Path.GetDirectoryName(projectPath)! + Path.DirectorySeparatorChar;
            List<string> shared = changedFiles.Where(f => !f.StartsWith(projectDir, StringComparison.OrdinalIgnoreCase)).ToList();
            if (shared.Count == 0 || FindRepoRoot(projectDir) is not { } repoRoot)
                return;

            string[] candidates = new[] { "*.csproj", "*.projitems", "*.props", "*.targets" }
                .SelectMany(pattern => Directory.EnumerateFiles(Path.Combine(repoRoot, "src"), pattern, SearchOption.AllDirectories))
                .Where(f => !string.Equals(f, projectPath, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var contents = candidates.ToDictionary(f => f, File.ReadAllText);

            Console.WriteLine("warning: edited files outside the project directory; build their other consumers:");
            foreach (string file in shared)
            {
                Console.WriteLine($"warning:   {file}");
                string pattern = @"[\\/]" + Regex.Escape(Path.GetFileName(Path.GetDirectoryName(file))!) + @"[\\/]" + Regex.Escape(Path.GetFileName(file)) + "\"";
                foreach ((string consumer, string text) in contents)
                {
                    if (Regex.IsMatch(text, pattern))
                        Console.WriteLine($"warning:     {consumer}{(text.Contains("<AllowUnsafeBlocks>true", StringComparison.Ordinal) ? "" : " (no AllowUnsafeBlocks in project file)")}");
                }
            }
        }

        private static string? FindRepoRoot(string start)
        {
            for (DirectoryInfo? dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "eng", "memorySafetyRules.targets")))
                    return dir.FullName;
            }
            return null;
        }
    }

    internal sealed class MigrationException(string message) : Exception(message);
}
