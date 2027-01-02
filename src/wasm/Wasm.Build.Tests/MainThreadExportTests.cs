// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

#nullable enable

namespace Wasm.Build.Tests;

public class MainThreadExportTests : WasmTemplateTestsBase
{
    private const string RuntimePackName = "Microsoft.NETCore.App.Runtime." + BuildEnvironment.ThreadedRuntimeIdentifier;
    private const string Success = "Concurrent managed Main exports passed";
    private const string DeadlineSuccess = "Reverse import inherited the parent deadline";
    private const string WorkerLossSuccess = "Worker loss closed pending interop";
    private const string DeferredSuccess = "Deferred managed Main exports passed";
    private const string SyncSuccess = "Window sync exports passed";

    public static bool RunThreadedTests => s_buildEnv.IsRunningOnCI ||
        File.Exists(GetThreadedPackPath(s_buildEnv.GetRuntimePackVersion(DefaultTargetFramework)));

    public MainThreadExportTests(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
        : base(output, buildContext)
    {
    }

    [ConditionalFact(nameof(RunThreadedTests))]
    [TestCategory("no-workload")]
    public Task Prebuilt() => PublishAndRun(relink: false);

    [ConditionalFact(nameof(RunThreadedTests))]
    public Task RelinkedAndTrimmed() => PublishAndRun(relink: true);

    [ConditionalFact(nameof(RunThreadedTests))]
    [TestCategory("no-workload")]
    public Task Deferred() => PublishAndRun(relink: false, deferred: true);

    private async Task PublishAndRun(bool relink, bool deferred = false)
    {
        const Configuration Config = Configuration.Release;
        const string Scenario = "MainThreadExportTest";
        string version = s_buildEnv.GetRuntimePackVersion(DefaultTargetFramework);
        string packagePath = GetThreadedPackPath(version);
        Assert.True(File.Exists(packagePath), $"The threaded Browser runtime pack is missing from the test feed: '{packagePath}'.");

        string extraProperties = $"<RuntimeIdentifier>{BuildEnvironment.ThreadedRuntimeIdentifier}</RuntimeIdentifier>";
        if (deferred)
            extraProperties += """
                <WasmJSThreadBlockingMode>PreventSynchronousJSExport</WasmJSThreadBlockingMode>
                <DefineConstants>$(DefineConstants);TEST_DEFERRED_MAIN_INTEROP</DefineConstants>
                """;
        ProjectInfo project = CopyTestAsset(Config, aot: false, TestAsset.WasmBasicTestApp, deferred ? "DeferredMainThreadExportTest" : Scenario,
            extraProperties: extraProperties);
        UpdateFile(Path.Combine("wwwroot", "index.html"), new Dictionary<string, string>
        {
            ["./main.js"] = "./main-thread-export-test.js",
        });
        string buildArgs = relink
            ? "-p:WasmBuildNative=true -p:PublishTrimmed=true"
            : "-p:WasmBuildNative=false -p:PublishTrimmed=false";
        PublishProject(project, Config, new PublishOptions(
            RuntimeType: RuntimeVariant.MultiThreaded,
            ExtraMSBuildArgs: buildArgs,
            AssertAppBundle: false), isNativeBuild: relink);
        AssertAppRestoredThreadedPack(project, version, packagePath);

        string framework = GetBinFrameworkDir(Config, forPublish: true);
        string obj = GetObjDir(Config);
        string linkedApp = Path.Combine(obj, "linked", "WasmBasicTestApp.dll");
        Assert.Equal(relink, File.Exists(linkedApp));
        string deployedWasm = Assert.Single(Directory.GetFiles(framework, "dotnet.native*.wasm"));
        const string NativeWasmFile = "dotnet.native.wasm";
        if (relink)
        {
            TestUtils.AssertSameFile(Path.Combine(obj, "wasm", "for-publish", NativeWasmFile), deployedWasm);
        }
        else
        {
            using ZipArchive package = ZipFile.OpenRead(packagePath);
            RuntimePackAssets expectedPack = new(packagePath, package);
            byte[] expected = expectedPack.ReadBytes($"runtimes/{BuildEnvironment.ThreadedRuntimeIdentifier}/native/{NativeWasmFile}");
            using FileStream actual = File.OpenRead(deployedWasm);
            Assert.Equal(SHA256.HashData(expected), SHA256.HashData(actual));
        }

        if (deferred)
        {
            await Run(DeferredSuccess, new() { ["mainInteropDeferred"] = "1" });
        }
        else
        {
            await Run(Success);
            await RunSync("ThrowWhenBlockingWait");
        }
        if (!relink && !deferred)
        {
            await RunSync("WarnWhenBlockingWait", expectBlockingWarning: true);
            await RunSync("DangerousAllowBlockingWait");
            await Run(DeadlineSuccess, new() { ["mainInteropDeadline"] = "1" }, timeoutMs: 90_000);
            await Run(WorkerLossSuccess, new() { ["mainInteropWorkerLoss"] = "1" });
        }

        Task RunSync(string mode, bool expectBlockingWarning = false) =>
            Run(SyncSuccess, new() { ["mainInteropBlockingMode"] = mode }, expectBlockingWarning: expectBlockingWarning);

        async Task Run(string expected, NameValueCollection? query = null, float? timeoutMs = null, bool? expectBlockingWarning = null)
        {
            bool sawBlockingWarning = false;
            await RunForPublishWithWebServer(new BrowserRunOptions(Config, TestScenario: Scenario, ExtraArgs: "--web-server-use-cop")
            {
                BrowserQueryString = query,
                OnConsoleMessage = (_, message) =>
                    sawBlockingWarning |= message.Contains("Blocking the thread with JS interop is dangerous", StringComparison.Ordinal),
                ExecuteAfterLoaded = async (_, page) =>
                {
                    if (deferred)
                        await page.Locator("#deferred-main-interop-click").ClickAsync();
                    await page.WaitForFunctionAsync("document.body.dataset.mainThreadExports !== undefined",
                        options: timeoutMs.HasValue ? new() { Timeout = timeoutMs.Value } : null);
                    Assert.Equal(expected, await page.Locator("body").GetAttributeAsync("data-main-thread-exports"));
                }
            });
            if (expectBlockingWarning.HasValue)
                Assert.Equal(expectBlockingWarning.Value, sawBlockingWarning);
        }
    }

    private static string GetThreadedPackPath(string version) =>
        Path.Combine(s_buildEnv.BuiltNuGetsPath, $"{RuntimePackName}.{version}.nupkg");

    private static void AssertAppRestoredThreadedPack(ProjectInfo project, string version, string packagePath)
    {
        string assetsPath = Path.Combine(Path.GetDirectoryName(project.ProjectFilePath)!, "obj", "project.assets.json");
        using FileStream stream = File.OpenRead(assetsPath);
        using JsonDocument assets = JsonDocument.Parse(stream);
        JsonElement dependencies = assets.RootElement.GetProperty("project").GetProperty("frameworks")
            .GetProperty(DefaultTargetFramework).GetProperty("downloadDependencies");
        JsonElement pack = Assert.Single(dependencies.EnumerateArray(), entry =>
            entry.GetProperty("name").GetString()?.StartsWith("Microsoft.NETCore.App.Runtime.", StringComparison.Ordinal) == true);
        Assert.Equal(RuntimePackName, pack.GetProperty("name").GetString());
        Assert.Equal($"[{version}, {version}]", pack.GetProperty("version").GetString());

        string packageId = RuntimePackName.ToLowerInvariant();
        TestUtils.AssertSameFile(packagePath, Path.Combine(project.NugetDir, packageId, version, $"{packageId}.{version}.nupkg"));
    }
}
