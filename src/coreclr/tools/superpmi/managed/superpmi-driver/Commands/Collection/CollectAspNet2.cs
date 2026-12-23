// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace SuperPmi.Driver;

/// <summary>
/// collect-aspnet2: a SuperPMI collection over the TechEmpower benchmarks, run with crank (https://github.com/dotnet/crank)
/// against a crank-agent on this machine.
/// </summary>
/// <example>superpmi-driver collect-aspnet2 --core_root C:\runtime\artifacts\bin\coreclr\windows.x64.Checked --output_mch aspnet2.mch</example>
internal static class CollectAspNet2
{
    // The crank_data directory that the tools run in (and write temp.mch, fail.mcl and the .mc files to).
    private static string s_workDirectory = "";

    private const int CrankPort = 5010;

    private static readonly (string Name, string[] ExtraArgs)[] s_scenarios =
    [
        // OrchardCMS
        ("about-sqlite", ["--config", "https://raw.githubusercontent.com/aspnet/Benchmarks/main/scenarios/orchard.benchmarks.yml"]),
        // JsonMVC
        ("mvc", ["--config", "https://raw.githubusercontent.com/aspnet/Benchmarks/main/scenarios/json.benchmarks.yml"]),
        // NoMvcAuth
        ("NoMvcAuth", ["--config", "https://raw.githubusercontent.com/aspnet/Benchmarks/main/src/BenchmarksApps/Mvc/benchmarks.jwtapi.yml"]),
        // PlatformPlaintext
        ("plaintext", ["--config", "https://raw.githubusercontent.com/aspnet/Benchmarks/main/scenarios/platform.benchmarks.yml"]),
    ];

    // Every scenario runs once with each of these DOTNET_* settings.
    private static readonly (string Name, string Value)[][] s_envVarSets =
    [
        [("Dummy", "0")], // Baseline with no environment variables set
        [("TieredCompilation", "0"), ("ReadyToRun", "0")],
        [("TC_PartialCompilation", "1")],
    ];

    private static readonly string s_localhostYml = $$$"""

        variables:
            applicationAddress: 127.0.0.1
            loadAddress: 127.0.0.1
            applicationPort: {{{CrankPort}}}
            applicationScheme: http
            loadPort: {{{CrankPort}}}
            loadScheme: http
        profiles:
            Localhost:
                variables:
                    serverAddress: "{{applicationAddress}}"
                jobs:
                    application:
                        endpoints:
                            - "{{applicationScheme}}://{{applicationAddress}}:{{applicationPort}}"
                    load:
                        endpoints:
                            - "{{loadScheme}}://{{loadAddress}}:{{loadPort}}"

        """.Replace("\r\n", "\n");

    public static Command CreateCommand()
    {
        Option<string> coreRoot = new("--core_root") { Description = "Path to built runtime bits (CORE_ROOT)." };
        Option<string> tfm = new("--tfm") { Description = "Target Framework Moniker (e.g., net12.0).", DefaultValueFactory = _ => "net12.0" };
        Option<string> outputMch = new("--output_mch") { Description = "File path to copy the resulting merged .mch to (expects a file path, not a directory)." };
        Option<string> workDir = new("--work_dir") { Description = "Optional path to a directory in which a new working directory will be created. If specified, a new subdirectory with a random name prefixed with 'aspnet2_' will be created inside this directory. Otherwise a system temp directory is used." };
        Option<bool> dryRun = new("--dryrun") { Description = "Run benchmarks only without collecting SPMI data or generating .mch files." };

        Command command = new("collect-aspnet2", "Cross-platform crank runner: a SuperPMI collection over the TechEmpower benchmarks with a local crank-agent.")
        {
            coreRoot, tfm, outputMch, workDir, dryRun,
        };

        command.SetAction(result => Run(result.GetValue(coreRoot), result.GetValue(tfm)!, result.GetValue(outputMch), result.GetValue(workDir), result.GetValue(dryRun)));
        return command;
    }

    private static int Run(string? coreRoot, string tfm, string? outputMch, string? workDir, bool dryRun)
    {
        if (!dryRun)
        {
            string? missing = coreRoot is null ? "--core_root" : outputMch is null ? "--output_mch" : null;
            if (missing is not null)
            {
                Console.Error.WriteLine($"{Driver.Name} collect-aspnet2: error: {missing} is required when not using --dryrun");
                return 2;
            }
        }

        string? coreRootPath = coreRoot is null ? null : CollectionUtil.FullPath(coreRoot);
        string? outputMchPath = outputMch is null ? null : CollectionUtil.FullPath(outputMch);

        Console.WriteLine("Running the script with the following parameters:");
        if (coreRoot is not null)
        {
            Console.WriteLine($"--core_root: {coreRootPath}");
        }

        Console.WriteLine($"--tfm: {tfm}");
        if (outputMch is not null)
        {
            Console.WriteLine($"--output_mch: {outputMchPath}");
        }

        if (workDir is not null)
        {
            Console.WriteLine($"--work_dir: {CollectionUtil.FullPath(workDir)}");
        }

        Console.WriteLine($"--dryrun: {(dryRun ? "True" : "False")}");

        string mcsCmd = "";
        if (!dryRun)
        {
            mcsCmd = Path.Combine(coreRootPath!, CollectionUtil.NativeExe("mcs"));
            if (!File.Exists(mcsCmd))
            {
                Console.Error.WriteLine($"Error: mcs[.exe] not found at {mcsCmd}. Ensure runtime bits include mcs.");
                return 2;
            }
        }

        string workDirBase;
        if (workDir is not null)
        {
            workDirBase = CollectionUtil.FullPath(workDir);
            Directory.CreateDirectory(workDirBase);
        }
        else
        {
            workDirBase = Directory.CreateTempSubdirectory("aspnet2_").FullName;
        }

        Console.WriteLine($"Using temp work directory: {workDirBase}");

        workDirBase = Path.Combine(workDirBase, "crank_data");

        // Start from a clean state rather than with what a previous run left behind.
        if (Directory.Exists(workDirBase))
        {
            Console.WriteLine($"Cleaning existing work directory {workDirBase} from previous run...");
            try
            {
                Directory.Delete(workDirBase, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new SpmiException($"Unable to remove {workDirBase}: {e.Message}");
            }
        }

        Directory.CreateDirectory(workDirBase);
        s_workDirectory = workDirBase;

        int exitCode = 0;
        Process? agentProcess = null;
        try
        {
            (agentProcess, string crankApp, string configPath) = SetupAndRunCrankAgent(workDirBase);

            foreach ((string scenarioName, string[] extraArgs) in s_scenarios)
            {
                for (int index = 0; index < s_envVarSets.Length; index++)
                {
                    (string Name, string Value)[] envVars = s_envVarSets[index];
                    string envVarsText = string.Join(", ", envVars.Select(v => $"{v.Name}={v.Value}"));
                    Console.WriteLine($"### Running {scenarioName} benchmark (set {index + 1}/{s_envVarSets.Length}: {envVarsText})... ###");
                    RunCrankScenario(crankApp, scenarioName, tfm, workDirBase, coreRootPath, configPath, dryRun, envVars, extraArgs);
                }
            }

            Console.WriteLine("Finished running benchmarks.");
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Error: {e.Message}");
            exitCode = 1;
        }

        Console.WriteLine("Cleaning up...");
        if (agentProcess is not null)
        {
            StopAgent(agentProcess);
        }

        try
        {
            if (!dryRun)
            {
                int mcFileCount = CollectionUtil.Glob(workDirBase, "*.mc").Count();
                if (mcFileCount == 0)
                {
                    Console.WriteLine("Error: No .mc files found.");
                    return 2;
                }

                Console.WriteLine($"Merging {mcFileCount} .mc files...");
                MergeMcFiles(mcsCmd, coreRootPath!, workDirBase, outputMchPath!);
            }
            else
            {
                Console.WriteLine("Dry run mode: Skipping SPMI data collection and .mch file generation.");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Error: {e.Message}");
            return 1;
        }

        if (!dryRun && File.Exists(outputMchPath))
        {
            Console.WriteLine($"Successfully created {outputMchPath}");
        }

        Console.WriteLine("Done.");
        return exitCode;
    }

    private static void MergeMcFiles(string mcsCmd, string coreRootPath, string workDirBase, string outputMchPath)
    {
        RunCommand([mcsCmd, "-merge", "-recursive", "-dedup", "-thin", "temp.mch", Path.Combine(workDirBase, "*.mc")]);

        // Clean.
        string jitLib = Path.Combine(coreRootPath, CollectionUtil.NativeDll("clrjit"));
        RunCommand([Path.Combine(coreRootPath, CollectionUtil.NativeExe("superpmi")), "-v", "ewmi", "-f", "fail.mcl", jitLib, "temp.mch"]);

        // Strip.
        if (FileUtil.IsNonzeroLengthFile(Path.Combine(workDirBase, "fail.mcl")))
        {
            Console.WriteLine("Replay had failures, cleaning...");
            RunCommand([mcsCmd, "-strip", "fail.mcl", "temp.mch", outputMchPath]);
        }
        else
        {
            Console.WriteLine("Replay was clean...");
            File.Copy(Path.Combine(workDirBase, "temp.mch"), outputMchPath, overwrite: true);
        }

        // Index.
        RunCommand([mcsCmd, "-toc", outputMchPath]);

        // Overall summary.
        Console.WriteLine("Merged summary for " + outputMchPath);
        RunCommand([mcsCmd, "-jitflags", outputMchPath]);

        Console.WriteLine($"Finished merging .mc files into {outputMchPath}");

        foreach (string mcFile in CollectionUtil.Glob(workDirBase, "*.mc").ToList())
        {
            File.Delete(mcFile);
        }

        File.Delete(Path.Combine(workDirBase, "temp.mch"));
        File.Delete(Path.Combine(workDirBase, "fail.mcl"));
    }

    /// <summary>Runs a command with the console inherited, retrying it on failure. Returns whether it succeeded.</summary>
    private static bool RunCommand(IReadOnlyList<string> command, int retries = 1)
    {
        Console.WriteLine($"Running command: {string.Join(" ", command)}");
        for (int attempt = 0; ;)
        {
            try
            {
                int exitCode = CollectionUtil.RunInherited(command, s_workDirectory);
                if (exitCode == 0)
                {
                    return true;
                }

                Console.WriteLine($"Command failed with return code {exitCode}");
            }
            catch (SpmiException e)
            {
                Console.WriteLine($"Failed to start command: {e.Message}");
            }

            attempt++;
            if (attempt > retries)
            {
                Console.WriteLine($"command failed after {retries} attempts");
                return false;
            }

            Thread.Sleep(TimeSpan.FromSeconds(3));
        }
    }

    /// <summary>
    /// Puts git on the PATH. Helix Windows machines don't have it (nor winget), and crank uses it to download the benchmarks.
    /// </summary>
    /// <remarks>Temporary, until https://github.com/dotnet/crank/pull/841 lands.</remarks>
    private static void EnsureGit(string destination)
    {
        if (CollectionUtil.Which("git") is not null)
        {
            Console.WriteLine("git found");
            return;
        }

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Console.WriteLine("git not found, downloading portable git...");
        string arch = CollectionUtil.HostArch() switch
        {
            "arm64" => "arm64",
            "x86" => "x86",
            _ => "x64",
        };
        string archSuffix = arch switch { "arm64" => "arm64", "x86" => "32-bit", _ => "64-bit" };
        List<(string Name, string Url)> assets = CollectionUtil.GetMinGitAssets();
        (string Name, string Url)? asset = assets
            .Where(a => CollectionUtil.MinGitAssetRegex().IsMatch(a.Name) && a.Name.Contains(archSuffix, StringComparison.Ordinal))
            .Select(a => ((string, string)?)a)
            .FirstOrDefault();
        if (asset is null)
        {
            string available = string.Join(", ", assets.Where(a => a.Name.Contains("MinGit", StringComparison.Ordinal)).Select(a => $"'{a.Name}'"));
            throw new SpmiException($"Unable to find MinGit asset for arch '{arch}'. Available assets: [{available}]");
        }

        CollectionUtil.InstallMinGit(asset.Value, destination);
    }

    /// <summary>Installs a .NET SDK from the channel with the official dotnet-install script.</summary>
    private static void InstallDotnetSdk(string channel, string installDir)
    {
        Directory.CreateDirectory(installDir);
        if (OperatingSystem.IsWindows())
        {
            string psScript =
                "[System.Net.ServicePointManager]::SecurityProtocol=[System.Net.SecurityProtocolType]::Tls12;"
                + "Invoke-WebRequest -UseBasicParsing -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile 'dotnet-install.ps1';"
                + $"$DotnetVersion='{channel.Replace("'", "''")}';$InstallDir='{installDir.Replace("'", "''")}';"
                + "& './dotnet-install.ps1' -Channel $DotnetVersion -InstallDir $InstallDir -NoPath";
            RunCommand(["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", psScript], retries: 3);
        }
        else
        {
            using TempDirectory temp = new();
            string scriptPath = Path.Combine(temp.Path, "dotnet-install.sh");
            CollectionUtil.DownloadFile("https://dot.net/v1/dotnet-install.sh", scriptPath);
            File.SetUnixFileMode(scriptPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            RunCommand([scriptPath, "--channel", channel, "--install-dir", installDir, "--no-path"], retries: 3);
        }
    }

    /// <summary>Installs crank and crank-agent, and starts the agent. Returns the agent process, the crank path and the Localhost profile.</summary>
    private static (Process Agent, string CrankApp, string LocalhostYml) SetupAndRunCrankAgent(string workDir)
    {
        string logsDir = Path.Combine(workDir, "logs");
        string buildDir = Path.Combine(workDir, "build");
        string toolsDir = Path.Combine(workDir, "dotnet_tools");
        string dotnetHomeDir = Path.Combine(workDir, "dotnet_home");
        string localhostYml = Path.Combine(workDir, "localhost.yml");
        EnsureGit(toolsDir);

        Environment.SetEnvironmentVariable("DOTNET_ROOT", dotnetHomeDir);
        Environment.SetEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", "1");
        Environment.SetEnvironmentVariable("DOTNET_MULTILEVEL_LOOKUP", "0");
        Environment.SetEnvironmentVariable("UseSharedCompilation", "false");
        foreach (string name in new[] { "NUGET_PLUGINS_CACHE_PATH", "NUGET_PACKAGES", "NUGET_HTTP_CACHE_PATH", "NUGET_SCRATCH" })
        {
            Environment.SetEnvironmentVariable(name, Path.Combine(workDir, name));
        }

        Console.WriteLine("Installing tools ...");
        Directory.CreateDirectory(logsDir);
        Directory.CreateDirectory(buildDir);
        Directory.CreateDirectory(dotnetHomeDir);
        Directory.CreateDirectory(toolsDir);

        // The SDK crank and crank-agent need; the latest LTS too, in case crank moves to it.
        InstallDotnetSdk("8.0", dotnetHomeDir);
        InstallDotnetSdk("LTS", dotnetHomeDir);

        // crank-agent runs the benchmarks, crank (the controller) schedules them.
        string dotnetExe = Path.Combine(dotnetHomeDir, CollectionUtil.NativeExe("dotnet"));
        RunCommand([dotnetExe, "tool", "install", "--tool-path", toolsDir, "Microsoft.Crank.Agent", "--version", "0.2.0-*"], retries: 3);
        RunCommand([dotnetExe, "tool", "install", "--tool-path", toolsDir, "Microsoft.Crank.Controller", "--version", "0.2.0-*"], retries: 3);

        // The PerfLab isn't reachable from here, so a Localhost profile defines the local environment.
        File.WriteAllText(localhostYml, s_localhostYml, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        Console.WriteLine("Starting crank-agent...");
        ProcessStartInfo startInfo = new(Path.Combine(toolsDir, CollectionUtil.NativeExe("crank-agent")),
            ["--url", $"http://*:{CrankPort}", "--log-path", logsDir, "--build-path", buildDir, "--dotnethome", dotnetHomeDir, "--build-timeout", "30"])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = s_workDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        Process agent = Process.Start(startInfo)!;
        agent.StandardInput.Close();
        agent.OutputDataReceived += (_, _) => { };
        agent.ErrorDataReceived += (_, _) => { };
        agent.BeginOutputReadLine();
        agent.BeginErrorReadLine();

        Console.WriteLine("Waiting 10s for crank-agent to start ...");
        Thread.Sleep(TimeSpan.FromSeconds(10));
        return (agent, Path.Combine(toolsDir, CollectionUtil.NativeExe("crank")), localhostYml);
    }

    private static void StopAgent(Process agent)
    {
        int pid = agent.Id;
        Console.WriteLine($"Terminating agent process {pid}...");
        if (OperatingSystem.IsWindows())
        {
            try
            {
                CollectionUtil.RunInherited(["taskkill", "/F", "/T", "/PID", pid.ToString()]);
            }
            catch (SpmiException e)
            {
                Console.WriteLine($"Failed to use taskkill: {e.Message}");
            }
        }

        try
        {
            agent.Kill(entireProcessTree: true);
            if (!agent.WaitForExit(TimeSpan.FromSeconds(10)))
            {
                throw new TimeoutException($"Timed out waiting for process {pid} to exit");
            }

            Console.WriteLine($"Agent process {pid} terminated gracefully.");
        }
        catch (Exception e)
        {
            Console.WriteLine($"Error during standard termination: {e.Message}");
        }
        finally
        {
            agent.Dispose();
        }
    }

    private static void RunCrankScenario(string crankApp, string scenarioName, string framework, string workDir, string? coreRootPath,
        string configPath, bool dryRun, (string Name, string Value)[] envVars, string[] extraArgs)
    {
        string spmiShim = CollectionUtil.NativeDll("superpmi-shim-collector");
        string clrjit = CollectionUtil.NativeDll("clrjit");
        List<string> command =
        [
            crankApp,
            "--config", "https://raw.githubusercontent.com/aspnet/Benchmarks/main/build/azure.profile.yml",
            "--config", "https://raw.githubusercontent.com/aspnet/Benchmarks/main/build/ci.profile.yml",
            "--config", "https://raw.githubusercontent.com/aspnet/Benchmarks/main/scenarios/steadystate.profile.yml",
            "--config", "https://raw.githubusercontent.com/dotnet/crank/main/src/Microsoft.Crank.Jobs.Wrk/wrk.yml",
            "--config", "https://raw.githubusercontent.com/dotnet/crank/main/src/Microsoft.Crank.Jobs.Bombardier/bombardier.yml",
            "--config", configPath,
            "--profile", "Localhost",
            "--scenario", scenarioName,
            "--application.framework", framework,
            "--application.channel", "edge",
            "--application.sdkVersion", "latest",
            "--application.noGlobalJson", "false",
            "--load.options.reuseBuild", "true",
            "--load.job", "bombardier", // Bombardier is more cross-platform friendly (wrk is Linux only).
            "--load.variables.connections", "16",
        ];

        if (!dryRun)
        {
            command.AddRange(
            [
                "--application.environmentVariables", $"DOTNET_JitName={spmiShim}",
                "--application.environmentVariables", $"SuperPMIShimLogPath={workDir}",
                "--application.environmentVariables", $"SuperPMIShimPath=./{clrjit}",
                "--application.environmentVariables", "DOTNET_EnableExtraSuperPmiQueries=1",
                "--application.options.outputFiles", Path.Combine(coreRootPath!, spmiShim),
                "--application.options.outputFiles", Path.Combine(coreRootPath!, clrjit),
                "--application.options.outputFiles", Path.Combine(coreRootPath!, CollectionUtil.NativeDll("coreclr")),
                "--application.options.outputFiles", Path.Combine(coreRootPath!, "System.Private.CoreLib.dll"),
                "--application.options.outputFiles", Path.Combine(coreRootPath!, CollectionUtil.NativeDll("System.Native")),
            ]);
        }

        foreach ((string name, string value) in envVars)
        {
            command.AddRange(["--application.environmentVariables", $"DOTNET_{name}={value}"]);
        }

        command.AddRange(extraArgs);
        RunCommand(command, retries: 3);
    }
}
