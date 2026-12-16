// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace SuperPmi.Driver;

/// <summary>
/// collect-nativeaot-app: a NativeAOT SuperPMI collection over a real-world, third-party application. It defaults to the
/// Aspire CLI (https://github.com/microsoft/aspire), but most repositories holding an executable project work, see --repo.
/// The project doesn't have to opt into AOT itself: PublishAot is turned on from the command line.
/// </summary>
/// <remarks>
/// The app is published with the SDK pointed at the locally built framework (IlcFrameworkPath, IlcSdkPath, ...), so that
/// the <c>*.ilc.rsp</c> response file the SDK writes describes a compilation against the runtime we want to collect over.
/// That response file is then replayed with the locally built ILC under the SuperPMI collector shim.
///
/// Signed applications can use --public_sign to preserve assembly identity without requiring RSA/SHA-1 signatures,
/// which can be blocked by the OS crypto policy.
///
/// Replaying it, rather than letting the SDK run the compilation, avoids native linking: <c>IlcToolsPath</c> points at a
/// directory holding no ILC, so the build stops right after the response file is written. Unix SDKs still check for a
/// platform linker; on Windows, <c>IlcUseEnvironmentalTools</c> skips the Visual C++ toolchain search.
///
/// Everything (clone, build, collect) happens on this machine, so it needs a Core_Root, a network connection and,
/// outside Windows, <c>git</c> and the platform linker.
///
/// The app is pinned to <see cref="DefaultCommit"/> so that it can't change under the collection; note that the SDK it
/// is built with is a channel, so it does move. Update DefaultCommit (and DefaultSdkChannel if the app moves to a newer
/// SDK) to pick up a newer version of the app.
/// </remarks>
internal static class CollectNativeAotApp
{
    // The Aspire CLI: a real-world, NativeAOT-published .NET application with a large dependency closure.
    private const string DefaultRepo = "microsoft/aspire";
    private const string DefaultBranch = "main";
    private const string DefaultCommit = "0b39431e7411552a856147c3bed0803ea69523f1";
    private const string DefaultProject = "src/Aspire.Cli/Aspire.Cli.csproj";

    // `global.json` is deliberately not parsed; this just has to be an SDK that satisfies it.
    private const string DefaultSdkChannel = "11.0";

    // The framework, as wildcards over Core_Root. Core_Root can't be handed to the SDK as is: it also holds test
    // dependencies (xunit, Newtonsoft.Json, ...) and the compilers themselves.
    private static readonly string[] s_frameworkAssemblyPatterns = ["System.*.dll", "Microsoft.*.dll", "mscorlib.dll", "netstandard.dll"];

    // Compatibility with response files written by older SDKs: options they spell as a plain flag but the ILC built
    // from this repo expects to have a value. Maps such an option to the value to use.
    private static readonly Dictionary<string, string> s_ilcRspFixups = new()
    {
        // Used to mean "emit stack trace metadata"; now takes one of 'frames', 'lines' or 'none'.
        ["--stacktracedata"] = "frames",
    };

    private static readonly UTF8Encoding s_utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private sealed record Options(
        string? CoreRoot, string? OutputMch, string? WorkDir, string? Dotnet, string Repo, string Branch, string Commit,
        string Project, string Rid, int? Parallelism, string SdkChannel, bool PublicSign, bool SkipCleanup);

    public static Command CreateCommand()
    {
        Option<string> coreRoot = new("--core_root") { Description = "Path to the Core_Root of a Checked build. Defaults to the Core_Root of the enclosing dotnet/runtime checkout." };
        Option<string> outputMch = new("--output_mch") { Description = "Path of the .mch file to produce. Defaults to a file named after the project in the current directory." };
        Option<string> workDir = new("--work_dir") { Description = "Directory to create the working directory of the collection in. Defaults to the system temp folder, in which case the working directory is removed again unless --skip_cleanup is passed." };
        Option<string> dotnet = new("--dotnet") { Description = "Path to the 'dotnet' executable to build the application with. By default an SDK is downloaded into the working directory." };
        Option<string> repo = new("--repo") { Description = "Application to collect over, either as a GitHub 'owner/name' or as a full clone URL.", DefaultValueFactory = _ => DefaultRepo };
        Option<string> branch = new("--branch") { Description = "Branch the commit to check out lives on.", DefaultValueFactory = _ => DefaultBranch };
        Option<string> commit = new("--commit") { Description = "Commit to check out.", DefaultValueFactory = _ => DefaultCommit };
        Option<string> project = new("--project") { Description = "Project to build, relative to the clone.", DefaultValueFactory = _ => DefaultProject };
        Option<string> rid = new("--rid") { Description = "Runtime identifier to publish for. Only the RID of the machine is supported: the collection uses the host's ILC and JIT.", DefaultValueFactory = _ => HostRid() };
        Option<int?> parallelism = new("--parallelism") { Description = "Number of threads ILC may use; it uses its own default when this isn't specified." };
        Option<string> sdkChannel = new("--sdk_channel") { Description = "dotnet-install channel to get the SDK to build the application with from.", DefaultValueFactory = _ => DefaultSdkChannel };
        Option<bool> publicSign = new("--public_sign") { Description = "Use public signing for collection-only builds of signed applications." };
        Option<bool> skipCleanup = new("--skip_cleanup") { Description = "Don't delete the working directory created under the system temp folder." };

        Command command = new("collect-nativeaot-app", "NativeAOT SuperPMI collection over a real-world application.")
        {
            coreRoot, outputMch, workDir, dotnet, repo, branch, commit, project, rid, parallelism, sdkChannel, publicSign, skipCleanup,
        };

        command.SetAction(result => Run(new Options(
            result.GetValue(coreRoot), result.GetValue(outputMch), result.GetValue(workDir), result.GetValue(dotnet),
            result.GetValue(repo)!, result.GetValue(branch)!, result.GetValue(commit)!, result.GetValue(project)!, result.GetValue(rid)!,
            result.GetValue(parallelism), result.GetValue(sdkChannel)!, result.GetValue(publicSign), result.GetValue(skipCleanup))));
        return command;
    }

    private static int Run(Options options)
    {
        string? coreRoot = options.CoreRoot is not null ? CollectionUtil.FullPath(options.CoreRoot) : DefaultCoreRoot();
        if (coreRoot is null)
        {
            Console.Error.WriteLine("Error: unable to locate Core_Root; pass --core_root explicitly.");
            return 1;
        }

        if (!Directory.Exists(coreRoot))
        {
            Console.Error.WriteLine($"Error: Core_Root {coreRoot} doesn't exist.");
            return 1;
        }

        string shimPath = Path.Combine(coreRoot, CollectionUtil.NativeDll("superpmi-shim-collector"));
        if (!File.Exists(shimPath))
        {
            Console.Error.WriteLine($"Error: {shimPath} not found.");
            return 1;
        }

        if (!Directory.Exists(Path.Combine(coreRoot, "aotsdk")))
        {
            Console.Error.WriteLine($"Error: {Path.Combine(coreRoot, "aotsdk")} not found. Is the NativeAOT framework built?");
            return 1;
        }

        if (options.Rid != HostRid())
        {
            Console.Error.WriteLine($"Error: --rid {options.Rid} isn't the RID of this machine ({HostRid()}); the collection runs "
                + "the host's ILC and JIT, so it can't cross-target.");
            return 1;
        }

        if (options.Parallelism is < 1)
        {
            Console.Error.WriteLine("Error: --parallelism must be at least 1.");
            return 1;
        }

        // The collection is named after the project, not the repository: a repository may well hold more than one
        // application worth collecting over.
        string name = Path.GetFileNameWithoutExtension(options.Project);
        string outputMch = options.OutputMch is not null ? CollectionUtil.FullPath(options.OutputMch) : Path.Combine(Environment.CurrentDirectory, $"{name}.mch");

        string workDir;
        bool removeWorkDir;
        if (options.WorkDir is not null)
        {
            workDir = Path.Combine(CollectionUtil.FullPath(options.WorkDir), $"{name}_spmi");
            Directory.CreateDirectory(workDir);
            removeWorkDir = false;
        }
        else
        {
            workDir = Directory.CreateTempSubdirectory($"{name}_spmi_").FullName;
            removeWorkDir = !options.SkipCleanup;
        }

        Console.WriteLine("Running with the following parameters:");
        Console.WriteLine($"  --core_root:    {coreRoot}");
        Console.WriteLine($"  --output_mch:   {outputMch}");
        Console.WriteLine($"  --repo:         {options.Repo}");
        Console.WriteLine($"  --commit:       {options.Commit}");
        Console.WriteLine($"  --project:      {options.Project}");
        Console.WriteLine($"  --rid:          {options.Rid}");
        Console.WriteLine($"  work directory: {workDir}");

        try
        {
            EnsureGit(Path.Combine(workDir, "tools"));

            string dotnet;
            if (options.Dotnet is not null)
            {
                dotnet = CollectionUtil.FullPath(options.Dotnet);
            }
            else
            {
                dotnet = InstallDotnetSdk(options.SdkChannel, Path.Combine(workDir, $"dotnet-{options.SdkChannel}"));
                Environment.SetEnvironmentVariable("DOTNET_ROOT", Path.GetDirectoryName(dotnet));
            }

            Console.WriteLine($"Using dotnet: {dotnet}");

            Environment.SetEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", "1");
            Environment.SetEnvironmentVariable("DOTNET_NOLOGO", "1");

            // Don't leave MSBuild nodes behind holding on to files in the working directory.
            Environment.SetEnvironmentVariable("MSBUILDDISABLENODEREUSE", "1");

            string cloneDir = Path.Combine(workDir, RepoName(options.Repo));
            CloneRepo(CloneUrl(options.Repo), options.Branch, options.Commit, cloneDir);
            string project = Path.GetFullPath(Path.Combine(cloneDir, options.Project));
            if (!File.Exists(project))
            {
                throw new SpmiException($"{project} doesn't exist; pass --project with a path relative to the clone.");
            }

            // The SuperPMI shim loads the JIT it wraps from SuperPMIShimPath. Use a copy of the JIT so that ILC doesn't
            // have the same binary loaded twice.
            string jitName = CollectionUtil.NativeDll("clrjit");
            string jitCopy = Path.Combine(workDir, $"{Path.GetFileNameWithoutExtension(jitName)}_superpmi{Path.GetExtension(jitName)}");
            File.Copy(Path.Combine(coreRoot, jitName), jitCopy, overwrite: true);

            string mcDir = Path.Combine(workDir, "mc");
            CollectionUtil.DeleteDirectoryIgnoringErrors(mcDir);
            Directory.CreateDirectory(mcDir);

            string frameworkDir = CreateFrameworkDir(coreRoot, Path.Combine(workDir, "framework"));
            string rspPath = GenerateIlcRsp(dotnet, project, cloneDir, options.Rid, workDir, coreRoot, frameworkDir, options.PublicSign);
            string collectionRsp = RewriteIlcRsp(rspPath, Path.Combine(workDir, $"{name}.ilc.rsp"), coreRoot, options.Parallelism);
            Collect(coreRoot, project, collectionRsp, mcDir, jitCopy);
            MergeMcFiles(coreRoot, mcDir, outputMch);

            Console.WriteLine("Done.");
            return 0;
        }
        catch (Exception exception)
        {
            // Anything but an SpmiException is a bug here rather than a failed collection, and the message alone
            // doesn't say where it came from.
            if (exception is not SpmiException)
            {
                Console.Error.WriteLine(exception);
            }

            Console.Error.WriteLine($"Error: {exception.Message}");
            return 1;
        }
        finally
        {
            if (removeWorkDir)
            {
                Console.WriteLine($"Removing {workDir} ...");
                CollectionUtil.DeleteDirectoryIgnoringErrors(workDir);
            }
        }
    }

    /// <summary>
    /// Runs a command with the console inherited, retrying it on failure. Returns whether it succeeded; with
    /// <paramref name="check"/>, a failure throws instead.
    /// </summary>
    private static bool RunCommand(IReadOnlyList<string> command, string? workingDirectory = null, IReadOnlyDictionary<string, string>? environment = null, int retries = 0, bool check = true)
    {
        for (int attempt = 0; ; attempt++)
        {
            Console.WriteLine($"Running: {string.Join(" ", command)}" + (workingDirectory is not null ? $" (cwd: {workingDirectory})" : ""));
            try
            {
                int exitCode = CollectionUtil.RunInherited(command, workingDirectory, environment);
                if (exitCode == 0)
                {
                    return true;
                }

                Console.WriteLine($"Command failed with exit code {exitCode}");
            }
            catch (SpmiException e)
            {
                Console.WriteLine($"Failed to start command: {e.Message}");
            }

            if (attempt >= retries)
            {
                return check ? throw new SpmiException($"Command failed: {string.Join(" ", command)}") : false;
            }

            Thread.Sleep(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>The .NET RID of the machine, e.g. "win-x64".</summary>
    private static string HostRid() =>
        $"{(OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux")}-{CollectionUtil.HostArch()}";

    /// <summary>The Checked Core_Root of the enclosing dotnet/runtime checkout, if there is one.</summary>
    private static string? DefaultCoreRoot()
    {
        string? coreRoot = CoreclrSettings.Create(arch: CollectionUtil.HostArch(), buildType: "Checked").CoreRoot;
        return Directory.Exists(coreRoot) ? coreRoot : null;
    }

    /// <summary>
    /// A directory for an MSBuild property that wants a trailing separator. Forward slashes are used everywhere: a
    /// trailing backslash would escape the quote around the argument.
    /// </summary>
    private static string MsbuildDirectory(string path) => path.Replace(Path.DirectorySeparatorChar, '/') + "/";

    private static string PowerShellQuote(string value) => value.Replace("'", "''");

    /// <summary>Puts git on the PATH; Helix Windows machines don't have it installed.</summary>
    private static void EnsureGit(string toolsDir)
    {
        if (CollectionUtil.Which("git") is not null)
        {
            return;
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new SpmiException("git is required but was not found on the PATH");
        }

        Console.WriteLine("git was not found, downloading portable git ...");
        string archSuffix = CollectionUtil.HostArch() switch { "arm64" => "arm64", "x86" => "32-bit", _ => "64-bit" };
        (string Name, string Url) asset = CollectionUtil.GetMinGitAssets()
            .Where(a => CollectionUtil.MinGitAssetRegex().IsMatch(a.Name) && a.Name.Contains(archSuffix, StringComparison.Ordinal))
            .Select(a => ((string, string)?)a)
            .FirstOrDefault() ?? throw new SpmiException("Unable to find a MinGit asset for " + archSuffix);

        CollectionUtil.InstallMinGit(asset, toolsDir);
        if (CollectionUtil.Which("git") is null)
        {
            throw new SpmiException($"git is still not on the PATH after unpacking {asset.Name}");
        }
    }

    /// <summary>
    /// Installs an SDK into <paramref name="installDir"/>. Whatever SDK the machine happens to have is deliberately not
    /// used: it varies from machine to machine, and may not satisfy the app's <c>global.json</c>.
    /// </summary>
    private static string InstallDotnetSdk(string channel, string installDir)
    {
        Directory.CreateDirectory(installDir);
        string dotnet = Path.Combine(installDir, CollectionUtil.NativeExe("dotnet"));
        if (File.Exists(dotnet))
        {
            Console.WriteLine($"Reusing the .NET SDK previously installed in {installDir}");
            return dotnet;
        }

        using (TempDir temp = new(changeDirectory: false))
        {
            if (OperatingSystem.IsWindows())
            {
                string scriptPath = Path.Combine(temp.Path, "dotnet-install.ps1");
                string script = "[System.Net.ServicePointManager]::SecurityProtocol=[System.Net.SecurityProtocolType]::Tls12;"
                    + "Invoke-WebRequest -UseBasicParsing -Uri 'https://dot.net/v1/dotnet-install.ps1'"
                    + $" -OutFile '{PowerShellQuote(scriptPath)}';"
                    + $"& '{PowerShellQuote(scriptPath)}' -Channel '{PowerShellQuote(channel)}'"
                    + $" -InstallDir '{PowerShellQuote(installDir)}' -NoPath";
                RunCommand(["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", script], retries: 3);
            }
            else
            {
                string scriptPath = Path.Combine(temp.Path, "dotnet-install.sh");
                CollectionUtil.DownloadFile("https://dot.net/v1/dotnet-install.sh", scriptPath);
                File.SetUnixFileMode(scriptPath, File.GetUnixFileMode(scriptPath) | UnixFileMode.UserExecute);
                RunCommand([scriptPath, "--channel", channel, "--install-dir", installDir, "--no-path"], retries: 3);
            }
        }

        if (!File.Exists(dotnet))
        {
            throw new SpmiException($"dotnet-install reported success but {dotnet} doesn't exist");
        }

        return dotnet;
    }

    /// <summary>Accepts both a GitHub "owner/name" shorthand and a full clone URL.</summary>
    private static string CloneUrl(string repo) =>
        repo.Contains("://", StringComparison.Ordinal) || repo.StartsWith("git@", StringComparison.Ordinal) ? repo : $"https://github.com/{repo}";

    /// <summary>The name of the repository, used to name the clone directory.</summary>
    private static string RepoName(string repo)
    {
        string name = repo.TrimEnd('/').Split('/')[^1];
        return name.EndsWith(".git", StringComparison.Ordinal) ? name[..^".git".Length] : name;
    }

    /// <summary>Clones the app (with its submodules) at <paramref name="commit"/>, reusing an existing clone if it matches.</summary>
    private static void CloneRepo(string url, string branch, string commit, string destination)
    {
        string? head = null;
        if (Directory.Exists(Path.Combine(destination, ".git")))
        {
            head = ProcessRunner.RunCapturedAsync(["git", "rev-parse", "HEAD"], destination).GetAwaiter().GetResult().Stdout.Trim();
        }

        if (head == commit)
        {
            Console.WriteLine($"Reusing the existing clone of {commit} in {destination}");
        }
        else
        {
            if (head is not null)
            {
                Console.WriteLine($"The clone in {destination} is at {(head.Length != 0 ? head : "an unknown commit")}, re-cloning ...");
            }

            CollectionUtil.DeleteDirectoryIgnoringErrors(destination);

            // Cloning a single commit needs it to be fetched explicitly; cloning the branch works anywhere.
            RunCommand(["git", "clone", "--quiet", "--config", "core.longpaths=true", "--branch", branch, url, destination], retries: 2);
            RunCommand(["git", "checkout", "--quiet", commit], destination);
        }

        // Also on a reused clone: a previous run may have been interrupted half way through this.
        RunCommand(["git", "submodule", "update", "--init", "--recursive", "--depth", "1", "--quiet"], destination);
    }

    /// <summary>
    /// The framework to compile against, for the SDK to reference through <c>IlcFrameworkPath</c>. The assemblies NativeAOT
    /// implements itself are left out: Core_Root holds them in their CoreCLR flavour, and the SDK takes the NativeAOT one
    /// from <c>aotsdk</c> (<c>IlcSdkPath</c>) instead.
    /// </summary>
    private static string CreateFrameworkDir(string coreRoot, string destination)
    {
        HashSet<string> privateAssemblies = [.. CollectionUtil.Glob(Path.Combine(coreRoot, "aotsdk"), "*.dll").Select(path => Path.GetFileName(path))];
        CollectionUtil.DeleteDirectoryIgnoringErrors(destination);
        Directory.CreateDirectory(destination);
        foreach (string pattern in s_frameworkAssemblyPatterns)
        {
            foreach (string assembly in CollectionUtil.Glob(coreRoot, pattern))
            {
                string assemblyName = Path.GetFileName(assembly);
                if (!privateAssemblies.Contains(assemblyName))
                {
                    File.Copy(assembly, Path.Combine(destination, assemblyName), overwrite: true);
                }
            }
        }

        Console.WriteLine($"Prepared {CollectionUtil.Glob(destination, "*.dll").Count()} framework assemblies in {destination}");
        return destination;
    }

    /// <summary>Publishes just far enough for the SDK to write the ILC response file.</summary>
    private static string GenerateIlcRsp(string dotnet, string project, string cloneDir, string rid, string workDir, string coreRoot, string frameworkDir, bool publicSign)
    {
        // Where the response file lands is up to the repository (Arcade, for one, redirects the intermediate output out
        // of the project directory), so look for it afterwards instead. Clear out any that a previous run left behind,
        // so that only the one we want can be found.
        foreach (string stale in CollectionUtil.Glob(cloneDir, "*.ilc.rsp", recursive: true).ToList())
        {
            File.Delete(stale);
        }

        string aotsdk = MsbuildDirectory(Path.Combine(coreRoot, "aotsdk"));
        List<string> signingArgs = [];
        if (publicSign)
        {
            // Set per project, so that unsigned applications and dependencies remain unsigned.
            string signingTargets = Path.Combine(workDir, "public_sign.targets");
            File.WriteAllText(signingTargets, """
                <Project>
                  <Target Name="SuperPmiPublicSign" BeforeTargets="CoreCompile" Condition="'$(SignAssembly)' == 'true'">
                    <PropertyGroup>
                      <PublicSign>true</PublicSign>
                      <DelaySign>false</DelaySign>
                    </PropertyGroup>
                  </Target>
                </Project>

                """.Replace("\r\n", "\n"), s_utf8NoBom);
            signingArgs.Add($"-p:CustomAfterMicrosoftCommonTargets={signingTargets}");
        }

        RunCommand(
            [dotnet, "publish", project,
             "-c", "Release",
             "-r", rid,
             "-p:PublishAot=true",
             "-p:UseSharedCompilation=false",
             "-p:IlcUseEnvironmentalTools=true",
             $"-p:IlcToolsPath={MsbuildDirectory(Path.Combine(workDir, "no_ilc_here"))}",
             $"-p:IlcSdkPath={aotsdk}",
             $"-p:IlcFrameworkNativePath={aotsdk}",
             $"-p:IlcFrameworkPath={MsbuildDirectory(frameworkDir)}",
             .. signingArgs],
            Path.GetDirectoryName(project), check: false);

        List<string> rspFiles = [.. CollectionUtil.Glob(cloneDir, "*.ilc.rsp", recursive: true).Order(StringComparer.Ordinal)];
        if (rspFiles.Count == 0)
        {
            throw new SpmiException($"No '*.ilc.rsp' file was written under {cloneDir}; the publish above must have failed before it got that far.");
        }

        if (rspFiles.Count > 1)
        {
            throw new SpmiException($"Expected the publish to write a single '*.ilc.rsp' file, but it wrote {rspFiles.Count}: {string.Join(", ", rspFiles)}. "
                + "Only projects that compile to a single native image are supported.");
        }

        Console.WriteLine($"Generated ILC response file: {rspFiles[0]}");
        return rspFiles[0];
    }

    /// <summary>
    /// The response file the collection runs with: the SDK's, plus the arguments that make ILC compile through the
    /// collector shim. Everything else is left as a real build has it.
    /// </summary>
    private static string RewriteIlcRsp(string originalRsp, string destination, string coreRoot, int? parallelism)
    {
        List<string> lines = [.. Py.SplitLines(File.ReadAllText(originalRsp, Encoding.UTF8))
            .Where(line => line.Trim().Length != 0)
            .Select(line => s_ilcRspFixups.TryGetValue(line, out string? value) ? $"{line}:{value}" : line)];
        if (parallelism is not null)
        {
            // IlcSingleThreaded makes the SDK write one of its own, and ILC only accepts a single value.
            lines.RemoveAll(line => line.StartsWith("--parallelism:", StringComparison.Ordinal));
        }

        lines.Add($"--jitpath:{Path.Combine(coreRoot, CollectionUtil.NativeDll("superpmi-shim-collector"))}");
        lines.Add("--codegenopt:EnableExtraSuperPmiQueries=1");
        if (parallelism is not null)
        {
            lines.Add($"--parallelism:{parallelism}");
        }

        // Echo it: the working directory doesn't survive a CI run, the log does.
        string text = string.Join("\n", lines) + "\n";
        File.WriteAllText(destination, text, s_utf8NoBom);
        Console.WriteLine($"--- {destination} ---\n{text}--- end of {Path.GetFileName(destination)} ---");
        return destination;
    }

    /// <summary>Replays the response file with the locally built ILC under the collector shim.</summary>
    private static void Collect(string coreRoot, string project, string rspPath, string mcDir, string jitPath)
    {
        string ilc = Path.Combine(coreRoot, "ilc-published", CollectionUtil.NativeExe("ilc"));
        if (!File.Exists(ilc))
        {
            throw new SpmiException($"Couldn't find {ilc}. Is the NativeAOT compiler built? (build.cmd clr.aot)");
        }

        Dictionary<string, string> environment = new()
        {
            ["SuperPMIShimLogPath"] = mcDir,
            ["SuperPMIShimPath"] = jitPath,
        };

        // A failed compilation leaves a truncated collection behind, so don't let it pass for a good one. The response
        // file may hold paths relative to the project directory, which is where the publish that wrote it ran, so run
        // ILC from there too.
        if (!RunCommand([ilc, $"@{rspPath}"], Path.GetDirectoryName(project), environment, check: false))
        {
            throw new SpmiException($"ILC failed; see the response file logged above ({rspPath}).");
        }
    }

    /// <summary>Merges the collected *.mc files into <paramref name="outputMch"/>, dropping contexts that don't replay.</summary>
    private static void MergeMcFiles(string coreRoot, string mcDir, string outputMch)
    {
        string mcs = Path.Combine(coreRoot, CollectionUtil.NativeExe("mcs"));
        string superPmi = Path.Combine(coreRoot, CollectionUtil.NativeExe("superpmi"));
        string jit = Path.Combine(coreRoot, CollectionUtil.NativeDll("clrjit"));

        List<string> mcFiles = [.. CollectionUtil.Glob(mcDir, "*.mc")];
        if (mcFiles.Count == 0)
        {
            throw new SpmiException($"No .mc files were produced in {mcDir}; the collection failed.");
        }

        Console.WriteLine($"Merging {mcFiles.Count} .mc files into {outputMch} ...");

        Directory.CreateDirectory(Path.GetDirectoryName(outputMch)!);
        string rawMch = Path.Combine(mcDir, "raw.mch");
        string cleanMch = Path.Combine(mcDir, "clean.mch");
        string failMcl = Path.Combine(mcDir, "fail.mcl");

        // Concatenate, without deduplicating yet: ILC asks the JIT to compile methods it rejects outright (e.g. reverse
        // P/Invoke stubs), and those contexts can't be hashed. The replay below drops them, after which deduplication
        // is safe.
        RunCommand([mcs, "-merge", "-recursive", rawMch, Path.Combine(mcDir, "*.mc")]);
        foreach (string mcFile in mcFiles)
        {
            File.Delete(mcFile);
        }

        // Drop the contexts that don't replay with the JIT they were collected with. A failed run with an empty failure
        // list is something worse (a mismatched JIT, say) than a few bad contexts, and would otherwise look like a
        // perfectly clean replay.
        bool replayed = RunCommand([superPmi, "-v", "ewmi", "-f", failMcl, jit, rawMch], check: false);
        int failures = File.Exists(failMcl) ? File.ReadLines(failMcl).Count() : 0;
        if (!replayed && failures == 0)
        {
            throw new SpmiException("superpmi replay failed without producing a list of failing method contexts; the JIT or the collection is bad.");
        }

        if (failures != 0)
        {
            Console.WriteLine($"Replay failed for {failures} method contexts, removing them ...");
            RunCommand([mcs, "-strip", "-thin", failMcl, rawMch, cleanMch]);
            File.Delete(rawMch);
        }
        else
        {
            Console.WriteLine("Replay was clean ...");
            cleanMch = rawMch;
        }

        // Deduplicate and drop the compilation results, as all the other collections do.
        RunCommand([mcs, "-removeDup", "-thin", cleanMch, outputMch]);
        if (!FileUtil.IsNonzeroLengthFile(outputMch))
        {
            throw new SpmiException($"{outputMch} wasn't produced or is empty; every method context must have failed to replay.");
        }

        RunCommand([mcs, "-toc", outputMch]);
        Console.WriteLine($"Summary for {outputMch}:");
        RunCommand([mcs, "-jitflags", outputMch], check: false);

        File.Delete(rawMch);
        File.Delete(cleanMch);
        File.Delete(failMcl);
    }
}
