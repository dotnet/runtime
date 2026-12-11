// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Xunit.Abstractions;
using Xunit;

#nullable enable

namespace Wasm.Build.Tests;

public class EnvVariablesTests : WasmTemplateTestsBase
{
    public EnvVariablesTests(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
        : base(output, buildContext)
    {
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunSimpleAppEnvVariables(bool applyCopHeaders)
    {
        Configuration config = Configuration.Release;
        ProjectInfo info = CopyTestAsset(config, false, TestAsset.WasmBasicTestApp, "EnvVariablesTest",
            extraProperties: applyCopHeaders ? "<WasmHostArguments>--apply-cop-headers</WasmHostArguments>" : "");

        BuildProject(info, config, new BuildOptions(AssertAppBundle: false), isNativeBuild: false);

        var options = new BrowserRunOptions(Configuration: config, TestScenario: "EnvVariablesTest")
        {
            ExecuteAfterLoaded = async (_, page) =>
            {
                Assert.Equal(applyCopHeaders, await page.EvaluateAsync<bool>("crossOriginIsolated"));
                var response = await page.APIRequest.GetAsync(page.Url);
                response.Headers.TryGetValue("cross-origin-opener-policy", out string? coop);
                response.Headers.TryGetValue("cross-origin-embedder-policy", out string? coep);
                Assert.Equal(applyCopHeaders ? "same-origin" : null, coop);
                Assert.Equal(applyCopHeaders ? "require-corp" : null, coep);
                await response.DisposeAsync();
            }
        };
        var result = await RunForBuildWithDotnetRun(options);
        Assert.Contains(result.TestOutput, m => m.Contains("foo=bar"));
        Assert.Contains(result.TestOutput, m => m.Contains("baz=boo"));
    }
}
