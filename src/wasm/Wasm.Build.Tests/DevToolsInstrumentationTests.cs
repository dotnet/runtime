// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Xunit.Abstractions;
using Xunit;

#nullable enable

namespace Wasm.Build.Tests;

public class DevToolsInstrumentationTests : WasmTemplateTestsBase
{
    public DevToolsInstrumentationTests(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
        : base(output, buildContext)
    {
    }

    // The JS interop records a performance.measure entry for every JSImport/JSExport call only
    // when <WasmDevToolsInstrumentation>true</WasmDevToolsInstrumentation> is set.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task JSInteropMeasuresAreOptIn(bool enabled)
    {
        Configuration config = Configuration.Release;
        ProjectInfo info = CopyTestAsset(config, false, TestAsset.WasmBasicTestApp, $"DevToolsInstrumentation_{enabled}",
            extraProperties: enabled ? "<WasmDevToolsInstrumentation>true</WasmDevToolsInstrumentation>" : "");

        BuildProject(info, config, new BuildOptions(AssertAppBundle: false), isNativeBuild: false);

        var result = await RunForBuildWithDotnetRun(new BrowserRunOptions(Configuration: config, TestScenario: "InteropMeasureTest"));
        Assert.Contains(result.TestOutput, m => m.Contains(enabled ? "interop measures: yes" : "interop measures: no"));
    }
}
