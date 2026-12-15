// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Specialized;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

#nullable enable

namespace Wasm.Build.Tests;

public class MultiThreadingTests : WasmTemplateTestsBase
{
    private const string EnableThreads = "<WasmEnableThreads>true</WasmEnableThreads>";

    public MultiThreadingTests(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
        : base(output, buildContext)
    {
    }

    [Theory]
    [InlineData(Configuration.Debug)]
    [InlineData(Configuration.Release)]
    public async Task BuildAndRun(Configuration config)
    {
        ProjectInfo info = CopyTestAsset(config, false, TestAsset.WasmBasicTestApp, "MultiThreadingTest", extraProperties: EnableThreads);
        (_, string output) = BuildProject(info, config, new BuildOptions(AssertAppBundle: false), isNativeBuild: false);
        AssertMultiThreadedRuntimePack(output);

        RunResult result = await RunForBuildWithDotnetRun(new BrowserRunOptions(config, TestScenario: "MultiThreadingTest"));
        AssertScenarioPassed(result);
    }

    [Fact]
    public async Task PublishTrimmedAndRun()
    {
        Configuration config = Configuration.Release;
        ProjectInfo info = CopyTestAsset(config, false, TestAsset.WasmBasicTestApp, "MultiThreadingTestPublish", extraProperties: EnableThreads);
        (_, string output) = PublishProject(info, config, new PublishOptions(AssertAppBundle: false, UseCache: false));
        AssertMultiThreadedRuntimePack(output);

        RunResult result = await RunForPublishWithWebServer(new BrowserRunOptions(config, TestScenario: "MultiThreadingTest", ExtraArgs: "--web-server-use-cop"));
        AssertScenarioPassed(result);
    }

    [Fact]
    public async Task Shutdown()
    {
        Configuration config = Configuration.Release;
        ProjectInfo info = CopyTestAsset(config, false, TestAsset.WasmBasicTestApp, "MultiThreadingShutdown", extraProperties: EnableThreads);
        (_, string output) = PublishProject(info, config, new PublishOptions(
            AssertAppBundle: false, RuntimeType: RuntimeVariant.MultiThreaded, ExtraMSBuildArgs: "-p:PublishReadyToRun=false"));
        AssertMultiThreadedRuntimePack(output);

        foreach (var (mode, exitCode) in new[] { ("success", 0), ("nonzero", 37), ("latched", 37) })
        {
            await RunForPublishWithWebServer(new BrowserRunOptions(
                Configuration: config,
                TestScenario: "MultiThreadingShutdown",
                BrowserQueryString: new NameValueCollection { { "mode", mode } },
                ExtraArgs: "--web-server-use-cop",
                ExpectedExitCode: exitCode)
            {
                ExecuteAfterLoaded = async (_, page) =>
                {
                    await page.WaitForFunctionAsync("globalThis.shutdownResult !== undefined");
                    int[] counts = await page.EvaluateAsync<int[]>("globalThis.shutdownResult.workers");
                    Assert.True(counts[0] > 0, "The runtime did not start a worker.");
                    Assert.Equal(counts[0], counts[1]);
                    Assert.Equal(exitCode, await page.EvaluateAsync<int>("globalThis.shutdownResult.status"));
                    Assert.Equal(new[] { exitCode }, await page.EvaluateAsync<int[]>("globalThis.shutdownResult.onExit"));
                }
            });
        }
    }

    private static void AssertMultiThreadedRuntimePack(string buildOutput)
    {
        string? runtimePackDir = ProjectProviderBase.TryGetRuntimePackDirFromBuildOutput(buildOutput);
        Assert.NotNull(runtimePackDir);
        Assert.Contains("runtime.multithread.browser-wasm", runtimePackDir, System.StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertScenarioPassed(RunResult result)
    {
        Assert.Contains(result.TestOutput, m => m.Contains("PASS JSWebWorker interop"));
        Assert.Contains(result.TestOutput, m => m.Contains("PASS sync HttpClient.Send"));
        Assert.Contains(result.TestOutput, m => m.Contains("PASS HttpClient on JSWebWorker"));
        Assert.Contains(result.TestOutput, m => m.Contains("failures=0"));
    }
}
