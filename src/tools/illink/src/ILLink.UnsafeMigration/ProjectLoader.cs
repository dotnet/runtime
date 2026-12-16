// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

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
            ImmutableArray<TargetProject> targets = [.. frameworks.Zip(commandLines, (framework, commandLine) =>
            {
                ProjectInfo info = CommandLineProject.CreateProjectInfo($"{name}({framework})", LanguageNames.CSharp, commandLine, Path.GetDirectoryName(projectPath)!, workspace);
                return new TargetProject(framework, workspace.AddProject(info.WithFilePath(projectPath)).Id);
            })];
            return new LoadedProject(workspace, targets);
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
