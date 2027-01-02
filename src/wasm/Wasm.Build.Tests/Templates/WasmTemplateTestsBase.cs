// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Playwright;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

#nullable enable

namespace Wasm.Build.Tests;

public class WasmTemplateTestsBase : BuildTestBase
{
    private readonly WasmSdkBasedProjectProvider _provider;
    private readonly string _extraBuildArgsBuild = "-p:WasmEnableHotReload=false";
    private readonly string _extraBuildArgsPublish = "-p:CompressionEnabled=false -p:WasmEnableHotReload=false";
    protected readonly PublishOptions _defaultPublishOptions;
    protected readonly BuildOptions _defaultBuildOptions;

    private static bool s_wasmTemplatesInstalled;
    private static readonly object s_wasmTemplatesLock = new();

    public WasmTemplateTestsBase(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext, ProjectProviderBase? provider = null)
        : base(provider ?? new WasmSdkBasedProjectProvider(output, DefaultTargetFramework), output, buildContext)
    {
        _provider = GetProvider<WasmSdkBasedProjectProvider>();
        _defaultPublishOptions = new PublishOptions(ExtraMSBuildArgs: _extraBuildArgsPublish);
        _defaultBuildOptions = new BuildOptions(ExtraMSBuildArgs: _extraBuildArgsBuild);
    }

    private Dictionary<string, string> browserProgramReplacements = new Dictionary<string, string>
        {
            { "while (true)", $"int i = 0;{Environment.NewLine}while (i++ < 0)" },  // the test has to be fast, skip the loop
            { "partial class StopwatchSample", $"return 42;{Environment.NewLine}partial class StopwatchSample" },
            { "Hello, Browser!", "TestOutput -> Hello, Browser!" }
        };

    private string GetProjectName(string idPrefix, bool aot, Configuration config, bool appendUnicodeToPath, bool avoidAotLongPathIssue = false) =>
        avoidAotLongPathIssue ? // https://github.com/dotnet/runtime/issues/103625
            $"{GetRandomId()}" :
            appendUnicodeToPath ?
                $"{idPrefix}_{config}_{aot}_{GetRandomId()}_{s_unicodeChars}" :
                $"{idPrefix}_{config}_{aot}_{GetRandomId()}";

    private (string projectName, string logPath, string nugetDir) InitProjectLocation(string idPrefix, Configuration config, bool aot, bool appendUnicodeToPath, bool avoidAotLongPathIssue = false)
    {
        string projectName = GetProjectName(idPrefix, aot, config, appendUnicodeToPath, avoidAotLongPathIssue);
        (string logPath, string nugetDir) = InitPaths(projectName);
        InitProjectDir(_projectDir, addNuGetSourceForLocalPackages: true);
        return (projectName, logPath, nugetDir);
    }

    public ProjectInfo CreateWasmTemplateProject(
        Template template,
        Configuration config,
        string idPrefix = "wbt",
        bool? appendUnicodeToPath = null,
        string extraArgs = "",
        bool runAnalyzers = true,
        bool addFrameworkArg = false,
        string extraProperties = "",
        string extraItems = "",
        string insertAtEnd = "")
    {
        (string projectName, string logPath, string nugetDir) =
            InitProjectLocation(idPrefix, config, false, appendUnicodeToPath ?? s_buildEnv.IsRunningOnCI);

        if (addFrameworkArg) {
            var defaultTarget = template switch
            {
                Template.BlazorWasm => DefaultTargetFrameworkForBlazorTemplate,
                _ => DefaultTargetFramework,
            };

            extraArgs += $" -f {defaultTarget}";
        }

        EnsureWasmTemplatesInstalled();

        // [diag] Log DOTNET_CLI_HOME inherited by the `dotnet new <template>` invocation.
        // The template engine reads installed templates from this location; if it differs
        // from the DOTNET_CLI_HOME used by EnsureWasmTemplatesInstalled, the template
        // won't be found.
        string inheritedCliHome = Environment.GetEnvironmentVariable("DOTNET_CLI_HOME") ?? "<unset>";
        string envVarsCliHome = s_buildEnv.EnvVars.TryGetValue("DOTNET_CLI_HOME", out string? evCliHome) ? evCliHome : "<unset-in-EnvVars>";
        _testOutput.WriteLine($"[diag] DOTNET_CLI_HOME inherited by `dotnet new {template.ToString().ToLower()}`: '{inheritedCliHome}' (buildEnv.EnvVars: '{envVarsCliHome}')");

        using DotNetCommand cmd = new DotNetCommand(s_buildEnv, _testOutput, useDefaultArgs: false);
        CommandResult result = cmd.WithWorkingDirectory(_projectDir)
            .WithEnvironmentVariable("NUGET_PACKAGES", _nugetPackagesDir)
            .ExecuteWithCapturedOutput($"new {template.ToString().ToLower()} {extraArgs}")
            .EnsureSuccessful();

        AddCoreClrProjectProperties(ref extraProperties, ref extraItems, ref insertAtEnd);
        AddWasmOptProjectProperties(ref extraProperties);

        string projectFilePath = Path.Combine(_projectDir, $"{projectName}.csproj");
        UpdateProjectFile(projectFilePath, runAnalyzers, extraProperties, extraItems, insertAtEnd);
        return new ProjectInfo(projectName, projectFilePath, logPath, nugetDir);
    }

    protected ProjectInfo CopyTestAsset(
        Configuration config,
        bool aot,
        TestAsset asset,
        string idPrefix,
        bool? appendUnicodeToPath = null,
        bool runAnalyzers = true,
        string extraProperties = "",
        string extraItems = "",
        string insertAtEnd = "")
    {
        (string projectName, string logPath, string nugetDir) =
            InitProjectLocation(idPrefix, config, aot, appendUnicodeToPath ?? s_buildEnv.IsRunningOnCI, avoidAotLongPathIssue: s_isWindows && aot);
        Utils.DirectoryCopy(Path.Combine(BuildEnvironment.TestAssetsPath, asset.Name), Path.Combine(_projectDir));
        if (!string.IsNullOrEmpty(asset.RunnableProjectSubPath))
        {
            _projectDir = Path.Combine(_projectDir, asset.RunnableProjectSubPath);
        }
        string projectFilePath = Path.Combine(_projectDir, $"{asset.Name}.csproj");

        if (EnvironmentVariables.UseJavascriptBundler)
        {
            extraProperties +=
            """
                <WasmBundlerFriendlyBootConfig>true</WasmBundlerFriendlyBootConfig>
                <WasmFingerprintAssets>false</WasmFingerprintAssets>
                <CompressionEnabled>false</CompressionEnabled>
            """;
        }

        AddCoreClrProjectProperties(ref extraProperties, ref extraItems, ref insertAtEnd);
        AddWasmOptProjectProperties(ref extraProperties);

        if (asset == TestAsset.BlazorBasicTestApp)
        {
            // The bootstrap SDK sets Blazor's build default before importing the workload manifest.
            insertAtEnd += """
                <PropertyGroup Condition="'$(TargetFramework)' == 'net12.0' and '$(RuntimeIdentifier)' == 'browser-wasm' and
                                          '$(UseMonoRuntime)' != 'true' and '$(PublishAot)' != 'true' and
                                          !Exists('$(MSBuildSDKsPath)/Microsoft.NET.Sdk.BlazorWebAssembly/targets/Microsoft.NET.Sdk.BlazorWebAssembly.BeforeCommon.targets')">
                    <EventSourceSupport Condition="'$(EventSourceSupport)' == ''">$(EnableDiagnostics)</EventSourceSupport>
                    <_WasmEventSourceSupportIsDefault Condition="'$(EventSourceSupport)' == ''">true</_WasmEventSourceSupportIsDefault>
                    <EventSourceSupport Condition="'$(EventSourceSupport)' == '' and '$(WasmNativeFlavor)' == 'Production' and
                                                   '$(BlazorWebAssemblyDiagnosticsEnabled)' != 'true'">false</EventSourceSupport>
                </PropertyGroup>
                """;
        }

        UpdateProjectFile(projectFilePath, runAnalyzers, extraProperties, extraItems, insertAtEnd);
        return new ProjectInfo(asset.Name, projectFilePath, logPath, nugetDir);
    }

    protected void UpdateProjectFile(string projectFilePath, bool runAnalyzers, string extraProperties, string extraItems, string insertAtEnd)
    {
        extraProperties += "<TreatWarningsAsErrors>true</TreatWarningsAsErrors>";
        if (runAnalyzers)
            extraProperties += "<RunAnalyzers>true</RunAnalyzers>";
        AddItemsPropertiesToProject(projectFilePath, extraProperties, extraItems, insertAtEnd);
    }

    protected static void AddWasmOptProjectProperties(ref string extraProperties)
    {
        if (EnvironmentVariables.UseWasmOpt)
            extraProperties += "<WasmRunWasmOpt>true</WasmRunWasmOpt>";
    }

    protected static void AddCoreClrProjectProperties(ref string extraProperties, ref string extraItems, ref string insertAtEnd)
    {
        string runtimePackVersion = s_buildEnv.GetRuntimePackVersion(DefaultTargetFramework);

        foreach (string targetFramework in new[] { DefaultTargetFramework, DefaultTargetFrameworkForBlazorTemplate }.Distinct())
        {
            extraItems +=
            $$"""
                <KnownFrameworkReference Update="Microsoft.NETCore.App"
                                         Condition="'$(RuntimeIdentifier)' == 'browser-wasm'">
                  <TargetingPackVersion Condition="'%(KnownFrameworkReference.TargetFramework)' == '{{targetFramework}}'">{{runtimePackVersion}}</TargetingPackVersion>
                  <LatestRuntimeFrameworkVersion Condition="'%(KnownFrameworkReference.TargetFramework)' == '{{targetFramework}}'">{{runtimePackVersion}}</LatestRuntimeFrameworkVersion>
                  <RuntimePackRuntimeIdentifiers Condition="'%(KnownFrameworkReference.TargetFramework)' == '{{targetFramework}}'">browser-wasm;%(RuntimePackRuntimeIdentifiers)</RuntimePackRuntimeIdentifiers>
                </KnownFrameworkReference>
            """;
            insertAtEnd +=
            $$"""
                <Target Name="_UpdateKnownCoreClrWebAssemblyPacks_{{targetFramework.Replace('.', '_')}}" BeforeTargets="ProcessFrameworkReferences"
                        Condition="'$(RuntimeIdentifier)' == 'browser-wasm'">
                    <ItemGroup>
                    <KnownWebAssemblySdkPack Update="@(KnownWebAssemblySdkPack)">
                        <WebAssemblySdkPackVersion Condition="'%(KnownWebAssemblySdkPack.TargetFramework)' == '{{targetFramework}}'">{{runtimePackVersion}}</WebAssemblySdkPackVersion>
                    </KnownWebAssemblySdkPack>
                    <KnownCrossgen2Pack Update="@(KnownCrossgen2Pack)">
                        <Crossgen2PackVersion Condition="'%(KnownCrossgen2Pack.TargetFramework)' == '{{targetFramework}}'">{{runtimePackVersion}}</Crossgen2PackVersion>
                    </KnownCrossgen2Pack>
                    <KnownILCompilerPack Update="@(KnownILCompilerPack)">
                        <ILCompilerPackVersion Condition="'%(KnownILCompilerPack.TargetFramework)' == '{{targetFramework}}'">{{runtimePackVersion}}</ILCompilerPackVersion>
                    </KnownILCompilerPack>
                    <KnownRuntimePack Update="@(KnownRuntimePack)">
                        <LatestRuntimeFrameworkVersion Condition="'%(KnownRuntimePack.TargetFramework)' == '{{targetFramework}}' and '%(KnownRuntimePack.RuntimePackLabels)' == 'NativeAOT'">{{runtimePackVersion}}</LatestRuntimeFrameworkVersion>
                    </KnownRuntimePack>
                    </ItemGroup>
                </Target>
            """;
        }
    }

    /// <summary>
    /// Installs the WASM browser template from the built nugets path
    /// using <c>dotnet new install</c> if needed. This is a no-op when
    /// the workload is already installed (templates come with the workload).
    /// </summary>
    private void EnsureWasmTemplatesInstalled()
    {
        if (s_buildEnv.IsWorkload)
            return;

        if (s_wasmTemplatesInstalled)
            return;

        lock (s_wasmTemplatesLock)
        {
            if (s_wasmTemplatesInstalled)
                return;

            string? templateNupkg = Directory.GetFiles(s_buildEnv.BuiltNuGetsPath, "Microsoft.NET.Runtime.WebAssembly.Templates.*.nupkg")
                .Where(f => !f.EndsWith(".symbols.nupkg", StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault();

            if (templateNupkg is null)
                throw new InvalidOperationException(
                    $"Could not find WebAssembly template nupkg in '{s_buildEnv.BuiltNuGetsPath}'");

            _testOutput.WriteLine($"[templates] Installing WASM templates from {templateNupkg} using {s_buildEnv.DotNet}");

            var psi = new ProcessStartInfo
            {
                FileName = s_buildEnv.DotNet,
                Arguments = $"new install \"{templateNupkg}\" --force",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            // Use the inherited DOTNET_CLI_HOME if set (Helix workitems set this to a
            // writable workitem path); otherwise fall back to TmpPath. Aligning with
            // the inherited value ensures `dotnet new install` and the subsequent
            // `dotnet new <template>` invocation share the same template cache —
            // those `dotnet new <template>` calls (via DotNetCommand with
            // useDefaultArgs:false) inherit DOTNET_CLI_HOME from the test process.
            string? inheritedCliHome = Environment.GetEnvironmentVariable("DOTNET_CLI_HOME");
            string dotnetCliHome = !string.IsNullOrWhiteSpace(inheritedCliHome)
                ? inheritedCliHome
                : Path.Combine(BuildEnvironment.TmpPath, ".dotnet-cli-home");
            Directory.CreateDirectory(dotnetCliHome);
            _testOutput.WriteLine($"[diag] DOTNET_CLI_HOME used by EnsureWasmTemplatesInstalled: '{dotnetCliHome}' (process inherited: '{inheritedCliHome ?? "<unset>"}')");

            // Use the same isolated environment as the rest of the test suite
            // (DOTNET_ROOT/DOTNET_INSTALL_DIR/PATH/NUGET_PACKAGES overrides), so
            // `dotnet new install` picks up the harness's SDK and NuGet config.
            foreach (var kvp in s_buildEnv.EnvVars)
                psi.Environment[kvp.Key] = kvp.Value;
            psi.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
            psi.Environment["DOTNET_CLI_HOME"] = dotnetCliHome;

            using var process = Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to start 'dotnet new install' process");

            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();

            const int processTimeoutMilliseconds = 120_000;
            if (!process.WaitForExit(processTimeoutMilliseconds))
            {
                try
                {
                    if (!process.HasExited)
                        process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }

                process.WaitForExit();

                string timedOutStdout = stdoutTask.GetAwaiter().GetResult();
                string timedOutStderr = stderrTask.GetAwaiter().GetResult();

                throw new InvalidOperationException(
                    $"'dotnet new install' timed out after {processTimeoutMilliseconds} ms.\nStdout: {timedOutStdout}\nStderr: {timedOutStderr}");
            }

            string stdout = stdoutTask.GetAwaiter().GetResult();
            string stderr = stderrTask.GetAwaiter().GetResult();

            if (process.ExitCode != 0)
                throw new InvalidOperationException(
                    $"'dotnet new install' failed with exit code {process.ExitCode}.\nStdout: {stdout}\nStderr: {stderr}");

            _testOutput.WriteLine($"[templates] WASM template install completed successfully");
            s_wasmTemplatesInstalled = true;
        }
    }

    public virtual (string projectDir, string buildOutput) PublishProject(
        ProjectInfo info,
        Configuration configuration,
        bool? isNativeBuild = null,
        bool? wasmFingerprintDotnetJs = null) => // null for unset properties
        BuildProjectCore(info, configuration, _defaultPublishOptions, isNativeBuild, wasmFingerprintDotnetJs);

    public virtual (string projectDir, string buildOutput) PublishProject(
        ProjectInfo info,
        Configuration configuration,
        PublishOptions publishOptions,
        bool? isNativeBuild = null,
        bool? wasmFingerprintDotnetJs = null) =>
        BuildProjectCore(
            info,
            configuration,
            publishOptions with { ExtraMSBuildArgs = $"{_extraBuildArgsPublish} {publishOptions.ExtraMSBuildArgs}" },
            isNativeBuild,
            wasmFingerprintDotnetJs
        );

    public virtual (string projectDir, string buildOutput) BuildProject(
        ProjectInfo info,
        Configuration configuration,
        bool? isNativeBuild = null,
        bool? wasmFingerprintDotnetJs = null) => // null for unset properties
        BuildProjectCore(info, configuration, _defaultBuildOptions, isNativeBuild, wasmFingerprintDotnetJs);

    public virtual (string projectDir, string buildOutput) BuildProject(
        ProjectInfo info,
        Configuration configuration,
        BuildOptions buildOptions,
        bool? isNativeBuild = null,
        bool? wasmFingerprintDotnetJs = null) =>
        BuildProjectCore(
            info,
            configuration,
            buildOptions with { ExtraMSBuildArgs = $"{_extraBuildArgsBuild} {buildOptions.ExtraMSBuildArgs}" },
            isNativeBuild,
            wasmFingerprintDotnetJs
        );

    private (string projectDir, string buildOutput) BuildProjectCore(
        ProjectInfo info,
        Configuration configuration,
        MSBuildOptions buildOptions,
        bool? isNativeBuild = null,
        bool? wasmFingerprintDotnetJs = null)
    {
        if (buildOptions.AOT)
        {
            buildOptions = buildOptions with { ExtraMSBuildArgs = $"{buildOptions.ExtraMSBuildArgs} -p:RunAOTCompilation=true -p:EmccVerbose=true" };
        }

        if (buildOptions.ExtraBuildEnvironmentVariables is null)
            buildOptions = buildOptions with { ExtraBuildEnvironmentVariables = new Dictionary<string, string>() };

        buildOptions.ExtraBuildEnvironmentVariables["TreatPreviousAsCurrent"] = "false";

        (CommandResult res, string logFilePath) = BuildProjectWithoutAssert(configuration, info.ProjectName, buildOptions);

        if (buildOptions.UseCache)
            _buildContext.CacheBuild(info, new BuildResult(_projectDir, logFilePath, true, res.Output));

        if (!buildOptions.ExpectSuccess)
        {
            res.EnsureFailed();
            return (_projectDir, res.Output);
        }

        if (EnvironmentVariables.UseJavascriptBundler && buildOptions.IsPublish)
        {
            string publicWwwrootDir = Path.GetFullPath(Path.Combine(GetBinFrameworkDir(configuration, forPublish: true), ".."));
            File.Copy(Path.Combine(BuildEnvironment.TestAssetsPath, "JavascriptBundlers", "package.json"), Path.Combine(publicWwwrootDir, "package.json"));
            File.Copy(Path.Combine(BuildEnvironment.TestAssetsPath, "JavascriptBundlers", "rollup.config.mjs"), Path.Combine(publicWwwrootDir, "rollup.config.mjs"));

            string npmPath = s_isWindows ? @"C:\Program Files\nodejs\npm.cmd" : "/bin/npm";
            ToolCommand npmCommand = new ToolCommand(npmPath, _testOutput).WithWorkingDirectory(publicWwwrootDir);
            npmCommand.Execute("install").EnsureSuccessful();
            npmCommand.Execute("run build").EnsureSuccessful();

            string publicDir = Path.Combine(publicWwwrootDir, "public");
            File.Copy(Path.Combine(publicWwwrootDir, "index.html"), Path.Combine(publicDir, "index.html"));

            buildOptions = buildOptions with { AssertAppBundle = false };
        }

        if (buildOptions.AssertAppBundle)
        {
            _provider.AssertWasmSdkBundle(configuration, buildOptions, IsUsingWorkloads, isNativeBuild, wasmFingerprintDotnetJs, res.Output);
        }
        return (_projectDir, res.Output);
    }

    private string StringReplaceWithAssert(string oldContent, string oldValue, string newValue)
    {
        string newContent = oldContent.Replace(oldValue, newValue);
        if (oldValue != newValue && oldContent == newContent)
            throw new XunitException($"Replacing '{oldValue}' with '{newValue}' did not change the content '{oldContent}'");

        return newContent;
    }

    protected void UpdateBrowserProgramFile() =>
        UpdateFile("Program.cs", browserProgramReplacements);

    protected void UpdateFile(string pathRelativeToProjectDir, Dictionary<string, string> replacements)
    {
        var path = Path.Combine(_projectDir, pathRelativeToProjectDir);
        // Normalize line endings so that replacement anchors containing '\n' match regardless of
        // whether the file was checked out with LF or CRLF (e.g. on Windows).
        string text = File.ReadAllText(path).Replace("\r\n", "\n");
        foreach (var replacement in replacements)
        {
            text = StringReplaceWithAssert(text, replacement.Key, replacement.Value);
        }
        File.WriteAllText(path, text);
    }

    protected void UpdateFile(string pathRelativeToProjectDir, string newContent)
    {
        var updatedFilePath = Path.Combine(_projectDir, pathRelativeToProjectDir);
        File.WriteAllText(updatedFilePath, newContent);
    }

    protected void ReplaceFile(string pathRelativeToProjectDir, string pathWithNewContent)
    {
        string newContent = File.ReadAllText(pathWithNewContent);
        UpdateFile(pathRelativeToProjectDir, newContent);
    }

    protected void DeleteFile(string pathRelativeToProjectDir)
    {
        var deletedFilePath = Path.Combine(_projectDir, pathRelativeToProjectDir);
        if (File.Exists(deletedFilePath))
        {
            File.Delete(deletedFilePath);
        }
    }

    /// <summary>
    /// Replaces the project's wwwroot/main.js with a minimal version that just calls
    /// runMainAndExit, without any JS interop calls (no setModuleImports / getAssemblyExports).
    /// This is needed for tests whose managed program does not use JS interop, because on
    /// CoreCLR-Wasm the trimmer drops System.Runtime.InteropServices.JavaScript when nothing
    /// roots it, causing the template main.js to fail at startup with
    /// Arg_TargetInvocationException out of JSHostImplementation.BindAssemblyExports.
    /// </summary>
    protected void ReplaceMainJsWithMinimalRunMain()
    {
        string mainJsPath = Path.Combine(_projectDir, "wwwroot", "main.js");
        File.Copy(Path.Combine(BuildEnvironment.TestAssetsPath, "EntryPoints", "minimal_main.js"), mainJsPath, overwrite: true);
    }

    protected void UpdateBrowserMainJs(string? targetFramework = null, bool forwardConsole = false)
    {
        targetFramework ??= DefaultTargetFramework;
        string mainJsPath = Path.Combine(_projectDir, "wwwroot", "main.js");
        string mainJsContent = File.ReadAllText(mainJsPath);
        Version targetFrameworkVersion = new Version(targetFramework.Replace("net", ""));

        string updatedMainJsContent = StringReplaceWithAssert(
            mainJsContent,
            ".create()",
            (targetFrameworkVersion.Major >= 8)
                    ? $".withConfig({{ forwardConsole: {forwardConsole.ToString().ToLowerInvariant()}, appendElementOnExit: true, logExitCode: true, exitOnUnhandledError: true }}).create()"
                    : ".withConfig({ appendElementOnExit: true, logExitCode: true }).create()"
            );

        if (targetFrameworkVersion.Major >= 11)
        {
            // runMainAndExit() is used instead of runMain() in net11.0+
            updatedMainJsContent = StringReplaceWithAssert(updatedMainJsContent, "runMain()", "runMainAndExit()");
        }
        else if (targetFrameworkVersion.Major >= 9)
        {
            // dotnet.run() is used instead of runMain() in net9.0+
            updatedMainJsContent = StringReplaceWithAssert(updatedMainJsContent, "runMain()", "dotnet.run()");
        }

        File.WriteAllText(mainJsPath, updatedMainJsContent);
    }

    // Keeping these methods with explicit Build/Publish in the name
    // so in the test code it is evident which is being run!
    public virtual async Task<RunResult> RunForBuildWithDotnetRun(RunOptions runOptions)
        => await BrowserRun(runOptions with { Host = RunHost.DotnetRun });

    public virtual async Task<RunResult> RunForPublishWithWebServer(RunOptions runOptions)
        => await BrowserRun(runOptions with { Host = RunHost.WebServer });

    private async Task<RunResult> BrowserRun(RunOptions runOptions)
    {
        if (EnvironmentVariables.UseJavascriptBundler)
        {
            runOptions = runOptions with { CustomBundleDir = Path.GetFullPath(Path.Combine(GetBinFrameworkDir(runOptions.Configuration, forPublish: true), "..", "public")) };
        }

        EnsureXHarnessAvailable();

        return runOptions.Host switch
        {
            RunHost.DotnetRun =>
                    await BrowserRunTest($"run -c {runOptions.Configuration} --no-build", _projectDir, runOptions),

            RunHost.WebServer =>
                    await BrowserRunTest($"{s_xharnessRunnerCommand} wasm webserver --app=. --web-server-use-default-files",
                        string.IsNullOrEmpty(runOptions.CustomBundleDir) ?
                            Path.GetFullPath(Path.Combine(GetBinFrameworkDir(runOptions.Configuration, forPublish: true), "..")) :
                            runOptions.CustomBundleDir,
                         runOptions),

            _ => throw new NotImplementedException(runOptions.Host.ToString())
        };
    }

    private async Task<RunResult> BrowserRunTest(string runArgs,
                                    string workingDirectory,
                                    RunOptions runOptions)
    {
        if (!string.IsNullOrEmpty(runOptions.ExtraArgs))
            runArgs += $" {runOptions.ExtraArgs}";

        runOptions.ServerEnvironment?.ToList().ForEach(
            kv => s_buildEnv.EnvVars[kv.Key] = kv.Value);

        using RunCommand runCommand = new RunCommand(s_buildEnv, _testOutput);
        ToolCommand cmd = runCommand.WithWorkingDirectory(workingDirectory);

        return await BrowserRun(cmd, runArgs, runOptions);
    }

    protected async Task<RunResult> BrowserRun(ToolCommand cmd, string runArgs, RunOptions runOptions)
    {
        var query = runOptions.BrowserQueryString ?? new NameValueCollection();
        if (runOptions is BrowserRunOptions browserOp && !string.IsNullOrEmpty(browserOp.TestScenario))
            query.Add("test", browserOp.TestScenario);
        var queryString = query.Count > 0 && query.AllKeys != null
            ? "?" + string.Join("&", query.AllKeys.SelectMany(key => query.GetValues(key)?.Select(value => $"{key}={value}") ?? Enumerable.Empty<string>()))
            : "";

        List<string> testOutput = new();
        List<string> consoleOutput = new();
        List<string> serverOutput = new();
        await using var runner = new BrowserRunner(_testOutput);
        var page = await runner.RunAsync(
            cmd,
            runArgs,
            locale: runOptions.Locale,
            onConsoleMessage: OnConsoleMessage,
            onServerMessage: OnServerMessage,
            onError: OnErrorMessage,
            modifyBrowserUrl: browserUrl => new Uri(new Uri(browserUrl), runOptions.BrowserPath + queryString).ToString(),
            timezoneId: runOptions.TimezoneId);

        _testOutput.WriteLine("Waiting for page to load");
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded, new() { Timeout = 1 * 60 * 1000 });

        if (runOptions is BlazorRunOptions)
        {
            // DOMContentLoaded fires as soon as the initial HTML is parsed,
            // but Blazor WebAssembly still needs to download the runtime,
            // assemblies, and render the component tree. Wait for actual
            // Blazor content to appear before interacting with the page.
            // The ".page" class comes from MainLayout.razor and is only
            // present after Blazor has rendered (client-side apps) or is
            // included in the initial server-rendered HTML (Blazor Web apps).
            _testOutput.WriteLine("Waiting for Blazor to finish rendering");
            await page.Locator(".page").WaitForAsync(new() { Timeout = 1 * 60 * 1000 });
        }

        if (runOptions.ExecuteAfterLoaded is not null)
        {
            await runOptions.ExecuteAfterLoaded(runOptions, page);
        }

        if (runOptions is BlazorRunOptions blazorOp && blazorOp.Test is not null)
            await blazorOp.Test(page);

        // The app may still be downloading assets and booting the runtime at this point,
        // which can take well over 10s on loaded CI machines (especially untrimmed CoreCLR builds).
        int timeoutSeconds = runOptions.TimeoutSeconds ?? 60;
        _testOutput.WriteLine($"Waiting up to {timeoutSeconds}s for the 'WASM EXIT' message");
        int exitCode = await runner.WaitForExitMessageAsync(TimeSpan.FromSeconds(timeoutSeconds));
        if (runOptions.ExpectedExitCode is not null && exitCode != runOptions.ExpectedExitCode)
            throw new Exception($"Expected exit code {runOptions.ExpectedExitCode} but got {exitCode}.\nconsoleOutput={string.Join("\n", consoleOutput)}");

        return new(exitCode, testOutput, consoleOutput, serverOutput);

        void OnConsoleMessage(string type, string msg)
        {
            _testOutput.WriteLine($"[{type}] {msg}");
            consoleOutput.Add(msg);
            OnTestOutput(msg);

            runOptions.OnConsoleMessage?.Invoke(type, msg);
        }

        void OnServerMessage(string msg)
        {
            serverOutput.Add(msg);
            OnTestOutput(msg);

            if (runOptions.OnServerMessage != null)
                runOptions.OnServerMessage(msg);
        }

        void OnTestOutput(string msg)
        {
            const string testOutputPrefix = "TestOutput -> ";
            if (msg.StartsWith(testOutputPrefix))
                testOutput.Add(msg.Substring(testOutputPrefix.Length));
        }

        void OnErrorMessage(string msg)
        {
            _testOutput.WriteLine($"[ERROR] {msg}");
            runOptions.OnErrorMessage?.Invoke(msg);
        }
    }

	protected void AssertWasmEndpointIntegrity(Configuration config, bool publish)
	{
		string manifestPath = Path.Combine(GetObjDir(config), $"staticwebassets.{(publish ? "publish" : "build")}.endpoints.json");
		using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
		JsonElement[] endpoints = manifest.RootElement.GetProperty("Endpoints").EnumerateArray()
			.Where(endpoint => endpoint.GetProperty("Selectors").GetArrayLength() == 0)
			.ToArray();
		JsonElement[] wasmEndpoints = endpoints.Where(endpoint =>
		{
			string route = Assert.IsType<string>(endpoint.GetProperty("Route").GetString());
			return route.StartsWith("_framework/", StringComparison.Ordinal);
		}).ToArray();
		Assert.NotEmpty(wasmEndpoints);
		Assert.All(wasmEndpoints, endpoint =>
		{
			Assert.Contains(endpoint.GetProperty("EndpointProperties").EnumerateArray(),
				property => property.GetProperty("Name").GetString() == "integrity"
					&& property.GetProperty("Value").GetString() is string hash
					&& hash.StartsWith("sha256-", StringComparison.Ordinal));
			Assert.Contains(endpoint.GetProperty("ResponseHeaders").EnumerateArray(),
				header => string.Equals(header.GetProperty("Name").GetString(), "ETag", StringComparison.OrdinalIgnoreCase));
		});
		JsonElement mainScript = Assert.Single(endpoints.Where(endpoint => endpoint.GetProperty("Route").GetString() == "main.js"));
		Assert.Contains(mainScript.GetProperty("EndpointProperties").EnumerateArray(),
			property => property.GetProperty("Name").GetString() == "integrity");
	}

    public string GetBinFrameworkDir(Configuration config, bool forPublish, string? framework = null, string? projectDir = null) =>
        _provider.GetBinFrameworkDir(config, forPublish, framework ?? DefaultTargetFramework, projectDir);

    public string GetObjDir(Configuration config, string? framework = null, string? projectDir = null) =>
        _provider.GetObjDir(config, framework ?? DefaultTargetFramework, projectDir);

    public BuildPaths GetBuildPaths(Configuration config, bool forPublish, string? projectDir = null) =>
        _provider.GetBuildPaths(config, forPublish, projectDir);

    public IDictionary<string, (string fullPath, bool unchanged)> GetFilesTable(string projectName, bool isAOT, BuildPaths paths, bool unchanged, string? bootConfigDir = null) =>
        _provider.GetFilesTable(projectName, isAOT, paths, unchanged, bootConfigDir);

    public IDictionary<string, FileStat> StatFiles(IDictionary<string, (string fullPath, bool unchanged)> fullpaths) =>
        _provider.StatFiles(fullpaths);

    // 2nd and next stats with fingerprinting require updated statistics
    public IDictionary<string, FileStat> StatFilesAfterRebuild(IDictionary<string, (string fullPath, bool unchanged)> fullpaths) =>
        _provider.StatFilesAfterRebuild(fullpaths);

    public void CompareStat(IDictionary<string, FileStat> oldStat, IDictionary<string, FileStat> newStat, IDictionary<string, (string fullPath, bool unchanged)> expected) =>
        _provider.CompareStat(oldStat, newStat, expected);
}
