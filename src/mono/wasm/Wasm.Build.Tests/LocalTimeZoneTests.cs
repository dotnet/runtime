// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

#nullable enable

namespace Wasm.Build.Tests
{
    public class LocalTimeZoneTests : WasmTemplateTestsBase
    {
        public LocalTimeZoneTests(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
            : base(output, buildContext)
        {
        }

        // https://github.com/dotnet/runtime/issues/138563
        [Theory]
        [BuildAndRun(config: Configuration.Release)]
        public async Task LocalTimeZoneFollowsBrowser(Configuration config, bool aot)
        {
            ProjectInfo info = CopyTestAsset(config, aot, TestAsset.WasmBasicTestApp, "local_timezone");
            ReplaceFile(Path.Combine("Common", "Program.cs"), Path.Combine(BuildEnvironment.TestAssetsPath, "EntryPoints", "LocalTimeZone.cs"));
            // The program does not use JS interop, see InvariantGlobalizationTests.
            ReplaceMainJsWithMinimalRunMain();
            PublishProject(info, config);

            // Base offsets do not depend on the current date or on the time zone of the machine running the test.
            foreach ((string timezoneId, string baseUtcOffset) in new[] { ("Asia/Kolkata", "05:30:00"), ("America/Los_Angeles", "-08:00:00") })
            {
                RunResult output = await RunForPublishWithWebServer(
                    new BrowserRunOptions(config, TestScenario: "DotnetRun", ExpectedExitCode: 42) { TimezoneId = timezoneId });
                Assert.Contains(output.TestOutput, m => m.Contains($"Local BaseUtcOffset is {baseUtcOffset}"));
            }
        }
    }
}
