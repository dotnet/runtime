// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

namespace Wasm.Build.Tests;

public class DeferredInteropTests : WasmTemplateTestsBase
{
    public DeferredInteropTests(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
        : base(output, buildContext)
    {
    }

    [Theory, TestCategory("no-workload")]
    [InlineData("DeferredInteropEvent")]
    [InlineData("DeferredInteropQueue")]
    public async Task DeferredInteropPreservesStartOrder(string scenario)
    {
        Configuration config = Configuration.Debug;
        ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.WasmBasicTestApp, "DeferredInterop",
            extraProperties: "<WasmJSThreadBlockingMode>PreventSynchronousJSExport</WasmJSThreadBlockingMode>");
        BuildProject(info, config);

        BrowserRunOptions options = new(config, TestScenario: scenario);
        if (scenario == "DeferredInteropEvent")
        {
            options = options with { ExecuteAfterLoaded = (_, page) => page.Locator("#deferred-interop-click").ClickAsync() };
        }

        RunResult result = await RunForBuildWithDotnetRun(options);
        Assert.Contains($"{scenario} passed", result.TestOutput);
    }
}
