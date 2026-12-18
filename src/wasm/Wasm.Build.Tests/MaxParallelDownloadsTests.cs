// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using Xunit.Abstractions;
using System.Text.RegularExpressions;
using Xunit;

#nullable enable

namespace Wasm.Build.Tests;

public class MaxParallelDownloadsTests : WasmTemplateTestsBase
{
    public MaxParallelDownloadsTests(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
        : base(output, buildContext)
    {
    }

    [Fact]
    public async Task NeverFetchMoreThanMaxAllowed()
    {
        Configuration config = Configuration.Release;
        ProjectInfo info = CopyTestAsset(config, false, TestAsset.WasmBasicTestApp, "MaxParallelDownloadsTests");
        BuildProject(info, config);

        // The limit is a runtime option, so one build covers both the serial and the parallel case.
        foreach (int downloadLimit in new[] { 1, 4 })
        {
            // With several slots, hold the native Wasm until WebCIL requests fill the slots, which
            // only happens if compiled WebCIL releases its slot before the native memory exists.
            bool holdNativeWasm = UseWebcil && downloadLimit > 1;
            RunResult result = await RunForBuildWithDotnetRun(new BrowserRunOptions(
                config,
                TestScenario: "MaxParallelDownloads",
                BrowserQueryString: new NameValueCollection
                {
                    { "maxParallelDownloads", downloadLimit.ToString() },
                    { "holdNativeWasm", holdNativeWasm ? "true" : "false" },
                }
            ));

            var regex = new Regex(@"Active downloads: (\d+)");
            foreach (var line in result.TestOutput)
            {
                var match = regex.Match(line);
                if (match.Success)
                {
                    int activeDownloads = int.Parse(match.Groups[1].Value);
                    Assert.True(activeDownloads <= downloadLimit, $"Active downloads exceeded the limit: {activeDownloads} > {downloadLimit}");
                }
            }

            if (holdNativeWasm)
            {
                Assert.Contains($"Requested {downloadLimit} WebCIL assets before releasing native Wasm", result.TestOutput);
            }
        }
    }
}
