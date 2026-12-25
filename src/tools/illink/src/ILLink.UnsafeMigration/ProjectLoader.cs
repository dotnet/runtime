// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ILLink.UnsafeMigration
{
    /// <summary>
    /// A target framework of the migrated project and the Roslyn project it loaded as. A target framework still on the
    /// legacy rules is <paramref name="RepairOnly"/>: it only gets unsafe contexts where shared code no longer compiles.
    /// </summary>
    internal readonly record struct TargetProject(string Framework, ProjectId Id, bool RepairOnly = false);

    /// <summary>The migrated project: one Roslyn project per target framework, in the order they were requested.</summary>
    internal sealed record LoadedProject(AdhocWorkspace Workspace, ImmutableArray<TargetProject> Targets) : IDisposable
    {
        public void Dispose() => Workspace.Dispose();
    }

    /// <summary>
    /// Loads a project from the compiler command line of a design-time build, the way <see cref="CommandLineProject"/>
    /// sees a <c>csc</c> invocation. References are built binaries, so unlike MSBuildWorkspace this never evaluates or
    /// design-time-builds the referenced projects, and the target frameworks load in parallel.
    /// </summary>
    internal static class ProjectLoader
    {
        // The dotnet host running this tool, so MSBuild comes from the same SDK.
        private static readonly string s_dotnetHost =
            Path.GetFileNameWithoutExtension(Environment.ProcessPath) is "dotnet" ? Environment.ProcessPath!
            : Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";

        public static async Task<LoadedProject> LoadAsync(
            string projectPath,
            IReadOnlyList<string> frameworks,
            IReadOnlyDictionary<string, string> properties,
            bool verbose,
            CancellationToken cancellationToken)
        {
            if (frameworks is [])
                frameworks = await GetTargetFrameworksAsync(projectPath, properties, cancellationToken).ConfigureAwait(false);

            // Each target framework builds into its own intermediate directory, so the design-time builds can run concurrently.
            string[][] commandLines = await Task.WhenAll(frameworks.Select(framework =>
                GetCompilerCommandLineAsync(projectPath, framework, properties, verbose, cancellationToken))).ConfigureAwait(false);

            AdhocWorkspace workspace = new();
            string name = Path.GetFileNameWithoutExtension(projectPath);
            string projectDirectory = Path.GetDirectoryName(projectPath)!;
            ImmutableArray<TargetProject> targets = [.. frameworks.Zip(commandLines, (framework, commandLine) =>
            {
                EnsureAnalyzersExist($"{name}({framework})", commandLine, projectDirectory);
                ProjectInfo info = CommandLineProject.CreateProjectInfo($"{name}({framework})", LanguageNames.CSharp, commandLine, projectDirectory, workspace);
                return new TargetProject(framework, workspace.AddProject(info.WithFilePath(projectPath)).Id);
            })];
            return new LoadedProject(workspace, targets);
        }

        // CommandLineProject throws an ArgumentNullException for an analyzer that doesn't exist,
        // e.g. a generator that isn't built in this configuration yet.
        private static void EnsureAnalyzersExist(string project, string[] commandLine, string projectDirectory)
        {
            CommandLineArguments arguments = CSharpCommandLineParser.Default.Parse(commandLine, projectDirectory, sdkDirectory: null);
            if (arguments.AnalyzerReferences.Select(a => Path.GetFullPath(a.FilePath, projectDirectory)).FirstOrDefault(path => !File.Exists(path)) is { } missing)
                throw new MigrationException($"{project}: analyzer '{missing}' doesn't exist. Build the project in this configuration first.");
        }

        private static async Task<IReadOnlyList<string>> GetTargetFrameworksAsync(string projectPath, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken)
        {
            JsonElement result = await RunMSBuildAsync(projectPath, properties, ["-getProperty:TargetFrameworks", "-getProperty:TargetFramework"], cancellationToken).ConfigureAwait(false);
            JsonElement values = result.GetProperty("Properties");

            string[] frameworks = values.GetProperty("TargetFrameworks").GetString()!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (frameworks is not [])
                return [.. frameworks.Distinct()];

            return values.GetProperty("TargetFramework").GetString() is { Length: > 0 } framework
                ? [framework]
                : throw new MigrationException($"'{projectPath}' has no target framework.");
        }

        /// <summary>
        /// Returns the files owned by another project that is on the updated rules: the nearest project up a file's
        /// directories that compiles it, e.g. the reference source of a contract that CoreLib's reference assembly
        /// also compiles. That project already migrated them, so their contracts must not change.
        /// </summary>
        /// <remarks>
        /// Owners are evaluated without a target framework, and only up a file's own directories, so a file compiled
        /// under a target framework condition or owned by a project elsewhere (e.g. a sibling <c>Common</c> folder) is
        /// not found, and is migrated like any other file.
        /// </remarks>
        public static async Task<ImmutableHashSet<string>> GetFilesOfEnrolledOwnersAsync(
            string projectPath,
            string? repoRoot,
            IEnumerable<string> files,
            IReadOnlyDictionary<string, string> properties,
            CancellationToken cancellationToken)
        {
            string projectDir = Path.GetDirectoryName(projectPath)! + Path.DirectorySeparatorChar;
            Dictionary<string, string[]> candidatesByDirectory = new(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string[]> chains = new(StringComparer.OrdinalIgnoreCase);
            foreach (string file in files.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (file.StartsWith(projectDir, StringComparison.OrdinalIgnoreCase))
                    continue;

                List<string> chain = [];
                for (string? dir = Path.GetDirectoryName(file); dir is not null && (repoRoot is null || (dir + Path.DirectorySeparatorChar).StartsWith(repoRoot, StringComparison.OrdinalIgnoreCase)); dir = Path.GetDirectoryName(dir))
                {
                    if (!candidatesByDirectory.TryGetValue(dir, out string[]? candidates))
                    {
                        candidates = [.. Directory.EnumerateFiles(dir, "*.csproj").Where(p => !string.Equals(p, projectPath, StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal)];
                        candidatesByDirectory[dir] = candidates;
                    }
                    chain.AddRange(candidates);
                }

                if (chain is not [])
                    chains[file] = [.. chain];
            }

            // Each candidate is evaluated once; a few at a time, as every evaluation is a separate MSBuild process.
            ConcurrentDictionary<string, (bool Enrolled, HashSet<string> Compile)> owners = new(StringComparer.OrdinalIgnoreCase);
            await Parallel.ForEachAsync(
                chains.Values.SelectMany(static c => c).Distinct(StringComparer.OrdinalIgnoreCase),
                new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken },
                async (candidate, ct) => owners[candidate] = await EvaluateOwnerAsync(candidate, properties, ct).ConfigureAwait(false)).ConfigureAwait(false);

            return ImmutableHashSet.CreateRange(StringComparer.OrdinalIgnoreCase, chains
                .Where(pair => pair.Value.Select(c => owners[c]).FirstOrDefault(o => o.Compile.Contains(Path.GetFullPath(pair.Key))) is { Enrolled: true })
                .Select(static pair => pair.Key));
        }

        private static async Task<(bool Enrolled, HashSet<string> Compile)> EvaluateOwnerAsync(string projectPath, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken)
        {
            JsonElement result;
            try
            {
                result = await RunMSBuildAsync(projectPath, properties, ["-getProperty:MemorySafetyRulesVersion", "-getItem:Compile"], cancellationToken).ConfigureAwait(false);
            }
            catch (MigrationException)
            {
                // A project that doesn't evaluate on its own (e.g. a traversal helper) owns nothing.
                return (false, []);
            }

            string projectDir = Path.GetDirectoryName(projectPath)!;
            bool enrolled = int.TryParse(result.GetProperty("Properties").GetProperty("MemorySafetyRulesVersion").GetString(), out int version) && version >= 2;
            HashSet<string> compile = new(
                result.GetProperty("Items").GetProperty("Compile").EnumerateArray().Select(item => Path.GetFullPath(item.GetProperty("Identity").GetString()!, projectDir)),
                StringComparer.OrdinalIgnoreCase);
            return (enrolled, compile);
        }

        // The design-time build MSBuildWorkspace runs: it computes the compiler command line without compiling or building references.
        private static async Task<string[]> GetCompilerCommandLineAsync(string projectPath, string framework, IReadOnlyDictionary<string, string> properties, bool verbose, CancellationToken cancellationToken)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            Dictionary<string, string> designTimeProperties = new(properties, StringComparer.OrdinalIgnoreCase)
            {
                ["TargetFramework"] = framework,
                ["DesignTimeBuild"] = "true",
                ["BuildingProject"] = "false",
                ["BuildProjectReferences"] = "false",
                ["SkipCompilerExecution"] = "true",
                ["ProvideCommandLineArgs"] = "true",
                // A CoreCompile input that never exists, so the target runs (and reports its command line) even when the
                // project is up to date. MSBuildWorkspace passes the same value.
                ["NonExistentFile"] = @"__NonExistentSubDir__\__NonExistentFile__",
            };

            JsonElement result = await RunMSBuildAsync(projectPath, designTimeProperties, ["-t:Compile", "-getItem:CscCommandLineArgs"], cancellationToken).ConfigureAwait(false);
            string[] commandLine = [.. result.GetProperty("Items").GetProperty("CscCommandLineArgs").EnumerateArray().Select(item => item.GetProperty("Identity").GetString()!)];
            if (commandLine is [])
                throw new MigrationException($"The design-time build of '{projectPath}' ({framework}) produced no compiler command line.");

            if (verbose)
                Console.WriteLine($"  design-time build {framework}: {stopwatch.Elapsed.TotalSeconds:F1}s");
            return commandLine;
        }

        // Runs 'dotnet msbuild' with -getProperty/-getItem, which print the requested values as JSON.
        private static async Task<JsonElement> RunMSBuildAsync(string projectPath, IReadOnlyDictionary<string, string> properties, IEnumerable<string> arguments, CancellationToken cancellationToken)
        {
            ProcessStartInfo startInfo = new(s_dotnetHost, ["msbuild", projectPath, "-nologo", "-nodeReuse:false", .. properties.Select(p => $"-p:{p.Key}={p.Value}"), .. arguments])
            {
                WorkingDirectory = Path.GetDirectoryName(projectPath)!,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            ProcessTextOutput output = await Process.RunAndCaptureTextAsync(startInfo, cancellationToken).ConfigureAwait(false);
            if (output.ExitStatus.ExitCode != 0)
                throw new MigrationException($"'dotnet {string.Join(' ', startInfo.ArgumentList)}' failed:{Environment.NewLine}{output.StandardOutput}{output.StandardError}");

            using JsonDocument document = JsonDocument.Parse(output.StandardOutput);
            return document.RootElement.Clone();
        }
    }
}
