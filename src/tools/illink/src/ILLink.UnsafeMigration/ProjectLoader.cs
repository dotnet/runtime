// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace ILLink.UnsafeMigration
{
    /// <summary>
    /// Loads a project into an <see cref="AdhocWorkspace"/> from the compiler command line of a design-time build, one
    /// Roslyn project per target framework. References are taken as built binaries, so unlike MSBuildWorkspace this
    /// never evaluates or design-time-builds the referenced projects, and target frameworks load in parallel.
    /// </summary>
    internal static class ProjectLoader
    {
        public static async Task<(AdhocWorkspace Workspace, List<ProjectId> Projects)> LoadAsync(
            string projectPath,
            IReadOnlyList<string> frameworks,
            IReadOnlyDictionary<string, string> properties,
            bool verbose,
            CancellationToken cancellationToken)
        {
            if (frameworks.Count == 0)
                frameworks = await GetTargetFrameworksAsync(projectPath, properties, cancellationToken).ConfigureAwait(false);

            string[][] commandLines = await Task.WhenAll(frameworks.Select(framework =>
                GetCompilerCommandLineAsync(projectPath, framework, properties, verbose, cancellationToken))).ConfigureAwait(false);

            var workspace = new AdhocWorkspace();
            var projects = new List<ProjectId>();
            string projectName = Path.GetFileNameWithoutExtension(projectPath);
            for (int i = 0; i < frameworks.Count; i++)
            {
                ProjectInfo info = CommandLineProject.CreateProjectInfo(
                    frameworks.Count == 1 && frameworks[i].Length == 0 ? projectName : $"{projectName}({frameworks[i]})",
                    LanguageNames.CSharp,
                    commandLines[i],
                    Path.GetDirectoryName(projectPath)!,
                    workspace);
                projects.Add(workspace.AddProject(info.WithFilePath(projectPath)).Id);
            }

            return (workspace, projects);
        }

        private static async Task<List<string>> GetTargetFrameworksAsync(string projectPath, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken)
        {
            JsonElement result = await RunMSBuildAsync(
                projectPath,
                properties,
                ["-getProperty:TargetFrameworks", "-getProperty:TargetFramework"],
                cancellationToken).ConfigureAwait(false);

            JsonElement values = result.GetProperty("Properties");
            string targetFrameworks = values.GetProperty("TargetFrameworks").GetString() ?? "";
            List<string> frameworks = targetFrameworks.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
            return frameworks.Count > 0 ? frameworks : [values.GetProperty("TargetFramework").GetString() ?? ""];
        }

        // The same design-time build MSBuildWorkspace runs: compute the compiler command line without compiling.
        private static async Task<string[]> GetCompilerCommandLineAsync(string projectPath, string framework, IReadOnlyDictionary<string, string> properties, bool verbose, CancellationToken cancellationToken)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            var designTimeProperties = new Dictionary<string, string>(properties, StringComparer.OrdinalIgnoreCase)
            {
                ["DesignTimeBuild"] = "true",
                ["BuildingProject"] = "false",
                ["BuildProjectReferences"] = "false",
                ["SkipCompilerExecution"] = "true",
                ["ProvideCommandLineArgs"] = "true",
            };
            if (framework.Length > 0)
                designTimeProperties["TargetFramework"] = framework;

            JsonElement result = await RunMSBuildAsync(
                projectPath,
                designTimeProperties,
                ["-t:Compile", "-getItem:CscCommandLineArgs"],
                cancellationToken).ConfigureAwait(false);

            string[] args = result.GetProperty("Items").GetProperty("CscCommandLineArgs")
                .EnumerateArray()
                .Select(item => item.GetProperty("Identity").GetString()!)
                .ToArray();
            if (args.Length == 0)
                throw new MigrationException($"The design-time build of '{projectPath}' ({framework}) produced no compiler command line.");

            if (verbose)
                Console.WriteLine($"  design-time build {framework}: {stopwatch.Elapsed.TotalSeconds:F1}s");
            return args;
        }

        private static async Task<JsonElement> RunMSBuildAsync(string projectPath, IReadOnlyDictionary<string, string> properties, IEnumerable<string> extraArgs, CancellationToken cancellationToken)
        {
            var startInfo = new ProcessStartInfo(GetDotNetPath())
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(projectPath)!,
            };
            startInfo.ArgumentList.Add("msbuild");
            startInfo.ArgumentList.Add(projectPath);
            startInfo.ArgumentList.Add("-nologo");
            startInfo.ArgumentList.Add("-nodeReuse:false");
            foreach ((string name, string value) in properties)
                startInfo.ArgumentList.Add($"-p:{name}={value}");
            foreach (string arg in extraArgs)
                startInfo.ArgumentList.Add(arg);

            using Process process = Process.Start(startInfo) ?? throw new MigrationException("Failed to start MSBuild.");
            Task<string> stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
            Task<string> stderr = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            string output = await stdout.ConfigureAwait(false);

            // -getProperty/-getItem print JSON on success; anything else is the build log.
            int json = output.IndexOf('{');
            if (process.ExitCode != 0 || json < 0)
                throw new MigrationException($"MSBuild failed for '{projectPath}' ({string.Join(' ', startInfo.ArgumentList.Skip(2))}):{Environment.NewLine}{output}{await stderr.ConfigureAwait(false)}");

            using JsonDocument document = JsonDocument.Parse(output.AsMemory(json));
            return document.RootElement.Clone();
        }

        // The dotnet host running this tool: <dotnet root>/shared/Microsoft.NETCore.App/<version>/.
        private static string GetDotNetPath()
        {
            string root = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
            string host = Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
            return File.Exists(host) ? host : "dotnet";
        }
    }
}
