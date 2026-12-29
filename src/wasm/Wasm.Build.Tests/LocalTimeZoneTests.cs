// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

#nullable enable

namespace Wasm.Build.Tests;

public class LocalTimeZoneTests : WasmTemplateTestsBase
{
    public LocalTimeZoneTests(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
        : base(output, buildContext)
    {
    }

    [Fact]
    public async Task LocalTimeZoneFollowsBrowser()
    {
        Configuration config = Configuration.Release;
        ProjectInfo info = CopyTestAsset(config, false, TestAsset.WasmBasicTestApp, "LocalTimeZoneTest");

        BuildProject(info, config, new BuildOptions(AssertAppBundle: false), isNativeBuild: false);

        // Base offsets do not depend on the current date or on the time zone of the machine running the test.
        foreach ((string timezoneId, string baseUtcOffset) in new[] { ("Asia/Kolkata", "05:30:00"), ("America/Los_Angeles", "-08:00:00") })
        {
            RunResult result = await RunForBuildWithDotnetRun(
                new BrowserRunOptions(Configuration: config, TestScenario: "LocalTimeZoneTest") { TimezoneId = timezoneId });
            Assert.Contains(result.TestOutput, m => m.Contains($"Local BaseUtcOffset is {baseUtcOffset}"));
        }
    }
}
