// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace SuperPmi.Driver;

/// <summary>collect-aspnet: a SuperPMI collection over the TechEmpower benchmarks, run on the ASP.NET perf lab machines with crank (https://github.com/dotnet/crank).</summary>
internal static class CollectAspNet
{
    // TODO: grpc/signalr, perhaps.
    private static readonly (string ConfigName, string Scenario)[] s_configNameScenarios =
    [
        ("platform", "plaintext"),
        ("json", "json"),
        ("plaintext", "mvc"),
        ("database", "fortunes_dapper"),
        ("database", "fortunes_ef_mvc_https"),
        ("database", "updates"),
        ("proxy", "proxy-yarp"),
        ("staticfiles", "static"),
        ("websocket", "websocket"),
        ("orchard", "about-sqlite"),
        ("signalr", "signalr"),
        ("grpc", "grpcaspnetcoreserver-grpcnetclient"),
        ("efcore", "NavigationsQuery"),
        ("efcore", "Funcletization"),
    ];

    private static readonly string[][] s_runtimeOptions =
    [
        ["Dummy=0"],
        ["TieredCompilation=0"],
        ["TieredPGO=0"],
        ["TieredPGO=1", "ReadyToRun=0"],
        ["ReadyToRun=0", "OSR_HitLimit=0", "TC_OnStackReplacement_InitialCounter=10"],
        ["TC_PartialCompilation=1"],
    ];

    private sealed record Settings(CoreclrSettings Coreclr, string SourceDirectory, string OutputMchPath);

    public static Command CreateCommand()
    {
        Option<string> sourceDirectory = new("-source_directory") { Description = "path to source directory" };
        Option<string> outputMchPath = new("-output_mch_path") { Description = "Absolute path to the mch file to produce" };
        Option<string> arch = new("-arch") { Description = "Architecture" };

        Command command = new("collect-aspnet", "Run a SuperPMI collection over the TechEmpower benchmarks with crank on the ASP.NET perf lab machines.")
        {
            sourceDirectory, outputMchPath, arch,
        };

        command.SetAction(result =>
        {
            Console.WriteLine(RuntimeInformation.FrameworkDescription);

            string? archValue = result.GetValue(arch);
            CoreclrSettings coreclr = CoreclrSettings.Create(arch: archValue, defaultBuildType: "Checked", requireBuiltCoreRoot: true, requireBuiltProductDir: true);

            string? sourceDirectoryValue = result.GetValue(sourceDirectory);
            if (sourceDirectoryValue is null || !Directory.Exists(sourceDirectoryValue))
            {
                throw new SpmiException("source_directory doesn't exist");
            }

            string? outputMchPathValue = result.GetValue(outputMchPath);
            if (outputMchPathValue is null || File.Exists(outputMchPathValue))
            {
                throw new SpmiException("output_mch_path already exist");
            }

            if (archValue is null || archValue.ToLowerInvariant() is not ("x64" or "arm64"))
            {
                throw new SpmiException("Unable to set arch");
            }

            BuildAndRun(new Settings(coreclr, sourceDirectoryValue, outputMchPathValue));
            return 0;
        });

        return command;
    }

    private static string DetermineNativeName(string baseLibName, string targetOs) => targetOs switch
    {
        "osx" => $"lib{baseLibName}.dylib",
        "linux" => $"lib{baseLibName}.so",
        "windows" => $"{baseLibName}.dll",
        _ => throw new SpmiException("Unknown OS."),
    };

    /// <summary>
    /// The benchmark machine to use. Where there is a choice, the less performant machines are targeted;
    /// see https://github.com/aspnet/Benchmarks/tree/main/scenarios.
    /// </summary>
    private static string DetermineBenchmarkMachine(CoreclrSettings coreclr) => coreclr.Arch switch
    {
        "x64" => coreclr.HostOs switch
        {
            "windows" => "aspnet-perf-win",
            "linux" => "aspnet-perf-lin",
            _ => throw new SpmiException("Invalid OS for x64."),
        },
        "arm64" => coreclr.HostOs == "linux" ? "aspnet-citrine-arm" : throw new SpmiException("Invalid OS for arm64."),
        _ => throw new SpmiException("Invalid arch."),
    };

    /// <summary>The tool from Core_Root, else from the product directory, else from the PATH.</summary>
    private static string FindTool(CoreclrSettings coreclr, string toolName)
    {
        if (coreclr.CoreRoot is not null && File.Exists(Path.Combine(coreclr.CoreRoot, toolName)))
        {
            string toolPath = Path.Combine(coreclr.CoreRoot, toolName);
            Log.Debug($"Using {toolName} from Core_Root: {toolPath}");
            return toolPath;
        }

        if (File.Exists(Path.Combine(coreclr.ProductLocation, toolName)))
        {
            string toolPath = Path.Combine(coreclr.ProductLocation, toolName);
            Log.Debug($"Using {toolName} from product build location: {toolPath}");
            return toolPath;
        }

        string? pathTool = FileUtil.FindOnPath(toolName);
        if (pathTool is not null)
        {
            Log.Debug($"Using {toolName} from PATH: {pathTool}");
            return pathTool;
        }

        throw new SpmiException("Tool " + toolName + " not found. Have you built the runtime repo and created a Core_Root, or put it on your PATH?");
    }

    /// <summary>Runs the scenarios under crank and collects them with SuperPMI.</summary>
    private static void BuildAndRun(Settings settings)
    {
        CoreclrSettings coreclr = settings.Coreclr;
        string sourceDirectory = settings.SourceDirectory;
        string targetArch = coreclr.Arch;
        string targetOs = coreclr.HostOs;
        string toolSuffix = targetOs == "windows" ? ".exe" : "";

        string checkedRoot = Path.Combine(sourceDirectory, "artifacts", "bin", "coreclr", $"{targetOs}.{targetArch}.Checked");
        string releaseRoot = Path.Combine(sourceDirectory, "artifacts", "bin", "coreclr", $"{targetOs}.{targetArch}.Release");

        // The repo's script installs dotnet.
        string dotnetInstallScriptPath = Path.Combine(sourceDirectory, "eng", "common", OperatingSystem.IsWindows() ? "dotnet-install.cmd" : "dotnet-install.sh");

        using (TempDirectory temp = new())
        {
            string tempLocation = temp.Path;
            Console.WriteLine("Executing in " + tempLocation);

            ProcessRunner.RunCommand([dotnetInstallScriptPath, "-Version", "8.0.0"], tempLocation, exitOnFail: true);
            Environment.SetEnvironmentVariable("DOTNET_MULTILEVEL_LOOKUP", "0");
            Environment.SetEnvironmentVariable("DOTNET_NOLOGO", "1");
            string dotnetPath = Path.Combine(sourceDirectory, ".dotnet");
            string dotnetExe = Path.Combine(dotnetPath, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
            Environment.SetEnvironmentVariable("DOTNET_ROOT", dotnetPath);

            // Install crank as a local tool.
            ProcessRunner.RunCommand([dotnetExe, "tool", "install", "Microsoft.Crank.Controller", "--version", "0.2.0-*", "--tool-path", tempLocation], tempLocation, exitOnFail: true);

            // Ideally this would be a sparse clone of just the scenarios, but that doesn't work locally.
            ProcessRunner.RunCommand(["git", "clone", "--quiet", "--depth", "1", "https://github.com/aspnet/benchmarks"], tempLocation, exitOnFail: true);

            string crankApp = Path.Combine(tempLocation, "crank");
            string mcsPath = FindTool(coreclr, "mcs" + toolSuffix);
            string superPmiPath = FindTool(coreclr, "superpmi" + toolSuffix);

            string mchFile = Path.GetFullPath(Path.Combine(settings.OutputMchPath, $"aspnet.run.{targetOs}.{targetArch}.checked.mch"));
            string benchmarkMachine = DetermineBenchmarkMachine(coreclr);

            string jitName = DetermineNativeName("clrjit", targetOs);
            string coreclrName = DetermineNativeName("coreclr", targetOs);
            string spmiName = DetermineNativeName("superpmi-shim-collector", targetOs);
            const string CorelibName = "System.Private.CoreLib.dll";

            string jitPath = Path.Combine(".", jitName);
            string jitLib = Path.Combine(checkedRoot, jitName);
            string coreclrLib = Path.Combine(releaseRoot, coreclrName);
            string corelib = Path.Combine(releaseRoot, CorelibName);
            string spmiLib = Path.Combine(checkedRoot, spmiName);

            foreach ((string configName, string scenario) in s_configNameScenarios)
            {
                string configFile = Path.Combine(tempLocation, "benchmarks", "scenarios", configName + ".benchmarks.yml");
                string[] crankArguments =
                [
                    "--config", configFile,
                    "--profile", benchmarkMachine,
                    "--scenario", scenario,
                    "--application.framework", "net9.0",
                    "--application.channel", "edge",
                    "--application.sdkVersion", "latest",
                    "--application.environmentVariables", "DOTNET_JitName=" + spmiName,
                    "--application.environmentVariables", "SuperPMIShimLogPath=.",
                    "--application.environmentVariables", "SuperPMIShimPath=" + jitPath,
                    "--application.environmentVariables", "DOTNET_EnableExtraSuperPmiQueries=1",
                    "--application.options.downloadFiles", "*.mc",
                    "--application.options.displayOutput", "true",
                    "--application.options.outputFiles", spmiLib,
                    "--application.options.outputFiles", jitLib,
                    "--application.options.outputFiles", coreclrLib,
                    "--application.options.outputFiles", corelib,
                ];

                foreach (string[] runtimeOptions in s_runtimeOptions)
                {
                    IEnumerable<string> runtimeArguments = runtimeOptions.SelectMany(option => new[] { "--application.environmentVariables", "DOTNET_" + option });

                    Console.WriteLine("");
                    Console.WriteLine("================================");
                    Console.WriteLine("Config: " + configName + " scenario: " + scenario + " options: " + string.Join(" ", runtimeOptions));
                    Console.WriteLine("================================");
                    Console.WriteLine("");

                    string[] description = ["--description", configName + "-" + scenario + "-" + string.Join("-", runtimeOptions)];
                    CollectionUtil.RunInherited([crankApp, .. crankArguments, .. description, .. runtimeArguments], tempLocation);
                }
            }

            // Merge.
            ProcessRunner.RunCommand([mcsPath, "-merge", "temp.mch", "*.mc", "-dedup", "-thin"], tempLocation);

            // Clean.
            ProcessRunner.RunCommand([superPmiPath, "-v", "ewmi", "-f", "fail.mcl", jitLib, "temp.mch"], tempLocation);

            // Strip.
            if (FileUtil.IsNonzeroLengthFile(Path.Combine(tempLocation, "fail.mcl")))
            {
                Console.WriteLine("Replay had failures, cleaning...");
                ProcessRunner.RunCommand([mcsPath, "-strip", "fail.mcl", "temp.mch", mchFile], tempLocation);
            }
            else
            {
                Console.WriteLine("Replay was clean...");
                File.Copy(Path.Combine(tempLocation, "temp.mch"), mchFile, overwrite: true);
            }

            // Index.
            ProcessRunner.RunCommand([mcsPath, "-toc", mchFile], tempLocation);

            // Overall summary.
            Console.WriteLine("Merged summary for " + mchFile);
            ProcessRunner.RunCommand([mcsPath, "-jitflags", mchFile], tempLocation);
        }
    }
}
