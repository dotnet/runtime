// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

#nullable enable

namespace Wasm.Build.Tests
{
    public class InvariantTimezoneTests : WasmTemplateTestsBase
    {
        public InvariantTimezoneTests(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
            : base(output, buildContext)
        {
        }

        public static IEnumerable<object?[]> InvariantTimezoneTestData(bool aot)
            => ConfigWithAOTData(aot)
                .Multiply(
                    new object?[] { null },
                    new object?[] { false },
                    new object?[] { true })
                .UnwrapItemsAsArrays();

        [Fact]
        public async Task PrebuiltHostIncludesDefaultTimezoneData()
            => await TestInvariantTimezone(Configuration.Debug, aot: false, invariantTimezone: null, isNativeBuild: false);

        [Theory]
        [MemberData(nameof(InvariantTimezoneTestData), parameters: new object[] { /*aot*/ false })]
        [TestCategory("native")]
        public async Task RelinkingWithoutAOT(Configuration config, bool aot, bool? invariantTimezone)
            => await TestInvariantTimezone(config, aot, invariantTimezone, isNativeBuild: true);

        [Fact]
        [TestCategory("native")]
        public async Task CustomTimezoneDataIsEmbeddedAndRebuilt()
        {
            Configuration config = Configuration.Debug;
            ProjectInfo info = CopyTestAsset(config, false, TestAsset.WasmBasicTestApp, "custom_timezone",
                extraItems: """<NativeFileReference Include="timezone-data.c" />""",
                extraProperties: "<WasmCustomTimezoneDataDirectory>custom timezone data</WasmCustomTimezoneDataDirectory>");
            ReplaceFile(Path.Combine("Common", "Program.cs"), Path.Combine(BuildEnvironment.TestAssetsPath, "EntryPoints", "CustomTimezone.cs"));
            File.WriteAllText(Path.Combine(_projectDir, "timezone-data.c"), "int native_timezone_test(void) { return 73; }");
            string directory = Path.Combine(_projectDir, "custom timezone data");
            WriteTimezoneData(directory, 123);

            BuildProject(info, config, new BuildOptions(UseCache: false), isNativeBuild: true);
            using (JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(GetObjDir(config), "staticwebassets.build.endpoints.json"))))
            {
                var endpoints = manifest.RootElement.GetProperty("Endpoints").EnumerateArray();
                Assert.NotEmpty(endpoints);
                Assert.DoesNotContain(endpoints, endpoint => endpoint.GetProperty("Route").GetString()!.Contains("timezone-data.o", StringComparison.Ordinal));
            }
            await CheckCustomTimezone("02:03:00", isPublish: false);

            var options = new PublishOptions(UseCache: false);
            PublishProject(info, config, options, isNativeBuild: true);
            AssertTimezoneObjectNotPublished(config);
            await CheckCustomTimezone("02:03:00");

            WriteTimezoneData(directory, -234);
            PublishProject(info, config, options, isNativeBuild: true);
            await CheckCustomTimezone("-03:54:00");

            string addedFile = Path.Combine(directory, "Custom", "Added");
            File.Copy(Path.Combine(directory, "Custom", "Test"), addedFile);
            File.AppendAllText(Path.Combine(directory, "zone.tab"), "XX\t+0000+00000\tCustom/Added\n");
            PublishProject(info, config, options, isNativeBuild: true);
            await CheckCustomTimezone("-03:54:00", addedOffset: "-03:54:00");

            byte[] payload = File.ReadAllBytes(addedFile);
            byte[] timezoneObject = File.ReadAllBytes(Path.Combine(GetObjDir(config), "wasm", "for-publish", "timezone", "timezone-data.o"));
            Assert.Equal(1, timezoneObject.AsSpan().Count(payload));

            WriteTzifFile(addedFile, 456);
            PublishProject(info, config, options, isNativeBuild: true);
            await CheckCustomTimezone("-03:54:00", addedOffset: "07:36:00");

            File.Delete(addedFile);
            File.WriteAllText(Path.Combine(directory, "zone.tab"), "XX\t+0000+00000\tCustom/Test\n");
            PublishProject(info, config, options, isNativeBuild: true);
            await CheckCustomTimezone("-03:54:00");

            string alternateDirectory = Path.Combine(_projectDir, "alternate timezone data");
            WriteTimezoneData(alternateDirectory, 345);
            PublishProject(info, config, options with { ExtraMSBuildArgs = "-p:WasmCustomTimezoneDataDirectory=\"alternate timezone data\"" }, isNativeBuild: true);
            await CheckCustomTimezone("05:45:00");

            PublishProject(info, config, options with { ExtraMSBuildArgs = "-p:WasmCustomTimezoneDataDirectory= -p:WasmBuildNative=true" }, isNativeBuild: true);
            RunResult restored = await RunForPublishWithWebServer(new BrowserRunOptions(config, TestScenario: "DotnetRun", ExpectedExitCode: 42));
            Assert.Contains("Asia/Tokyo: 09:00:00", restored.TestOutput);
            Assert.Contains("Custom/Test: not found", restored.TestOutput);

            async Task CheckCustomTimezone(string offset, string? addedOffset = null, bool isPublish = true)
            {
                var runOptions = new BrowserRunOptions(config, TestScenario: "DotnetRun", ExpectedExitCode: 42);
                RunResult result = isPublish ? await RunForPublishWithWebServer(runOptions) : await RunForBuildWithDotnetRun(runOptions);
                Assert.Contains("Native timezone test: 73", result.TestOutput);
                Assert.Contains($"Custom/Test: {offset}", result.TestOutput);
                Assert.Contains("Enumerated Custom/Test: True", result.TestOutput);
                Assert.Contains($"Enumerated Custom/Added: {addedOffset is not null}", result.TestOutput);
                Assert.Contains($"Custom/Added: {addedOffset ?? "not found"}", result.TestOutput);
                Assert.Contains("Asia/Tokyo: not found", result.TestOutput);
                Assert.Contains("UTC: 00:00:00", result.TestOutput);
            }
        }

        [Theory]
        [InlineData("<InvariantTimezone>true</InvariantTimezone>", "cannot be used with InvariantTimezone=true", "empty")]
        [InlineData("", "must contain zone.tab and compiled TZif files", "empty")]
        [InlineData("", "must contain zone.tab and compiled TZif files", "zone.tab-only")]
        [InlineData("", "must contain zone.tab and compiled TZif files", "wrong-case-zone-tab")]
        [InlineData("", "must contain zone.tab and compiled TZif files", "source")]
        [InlineData("", "does not exist", "missing")]
        [InlineData("", "must use only letters, digits", "invalid-name")]
        [TestCategory("native")]
        public void CustomTimezoneDataRejectsInvalidConfiguration(string extraProperties, string error, string data)
        {
            ProjectInfo info = CopyTestAsset(Configuration.Debug, false, TestAsset.WasmBasicTestApp, "invalid_custom_timezone",
                extraProperties: $"<WasmCustomTimezoneDataDirectory>timezone-data</WasmCustomTimezoneDataDirectory>{extraProperties}");
            string directory = Path.Combine(_projectDir, "timezone-data");
            if (data != "missing")
                Directory.CreateDirectory(directory);

            if (data is "zone.tab-only" or "source")
                File.WriteAllText(Path.Combine(directory, "zone.tab"), "JP\t+353916+1394441\tAsia/Tokyo\n");
            if (data == "wrong-case-zone-tab")
                WriteTimezoneData(directory, 123, zoneTabFileName: "Zone.tab");
            if (data == "source")
                File.WriteAllText(Path.Combine(directory, "asia"), "Zone Asia/Tokyo 9:00 - JST\n");
            if (data == "invalid-name")
            {
                WriteTimezoneData(directory, 123);
                File.WriteAllText(Path.Combine(directory, "bad,name"), "");
            }

            (string _, string output) = PublishProject(info, Configuration.Debug, new PublishOptions(ExpectSuccess: false));
            Assert.Contains(error, output);
        }

        private static void WriteTimezoneData(string directory, int offsetMinutes, string zoneTabFileName = "zone.tab")
        {
            Directory.CreateDirectory(Path.Combine(directory, "Custom"));
            WriteTzifFile(Path.Combine(directory, "Custom", "Test"), offsetMinutes);
            File.WriteAllText(Path.Combine(directory, zoneTabFileName), "XX\t+0000+00000\tCustom/Test\n");
        }

        private static void WriteTzifFile(string path, int offsetMinutes)
        {
            byte[] data = new byte[54];
            "TZif"u8.CopyTo(data);
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(36), 1);
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(40), 4);
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(44), offsetMinutes * 60);
            "TST\0"u8.CopyTo(data.AsSpan(50));
            File.WriteAllBytes(path, data);
        }

        private async Task TestInvariantTimezone(Configuration config, bool aot, bool? invariantTimezone, bool? isNativeBuild = null)
        {
            string extraProperties = isNativeBuild switch
            {
                true => "<WasmBuildNative>true</WasmBuildNative>",
                false => "<WasmBuildNative>false</WasmBuildNative>",
                null => ""
            };
            if (invariantTimezone != null)
            {
                extraProperties = $"{extraProperties}<InvariantTimezone>{invariantTimezone}</InvariantTimezone>";
            }
            if (invariantTimezone == true)
            {
                if (isNativeBuild == false)
                    throw new System.ArgumentException("InvariantTimezone=true requires a native build");
                // -p:InvariantTimezone=true triggers native build, isNativeBuild is not undefined anymore
                isNativeBuild = true;
            }

            string prefix = $"invariant_{invariantTimezone?.ToString() ?? "unset"}";
            ProjectInfo info = CopyTestAsset(config, aot, TestAsset.WasmBasicTestApp, prefix, extraProperties: extraProperties);
            ReplaceFile(Path.Combine("Common", "Program.cs"), Path.Combine(BuildEnvironment.TestAssetsPath, "EntryPoints", "InvariantTimezone.cs"));
            PublishProject(info, config, isNativeBuild: isNativeBuild);
            AssertTimezoneObjectNotPublished(config);

            RunResult output = await RunForPublishWithWebServer(new BrowserRunOptions(config, TestScenario: "DotnetRun", ExpectedExitCode: 42));
            Assert.Contains(output.TestOutput, m => m.Contains("UTC BaseUtcOffset is 0"));
            if (invariantTimezone == true)
            {
                Assert.Contains(output.TestOutput, m => m.Contains("Could not find Asia/Tokyo"));
            }
            else
            {
                Assert.Contains(output.TestOutput, m => m.Contains("Asia/Tokyo BaseUtcOffset is 09:00:00"));
            }
        }

        private void AssertTimezoneObjectNotPublished(Configuration config)
        {
            string publishDir = Path.Combine(GetBuildPaths(config, forPublish: true).BinDir, "publish");
            Assert.Empty(Directory.EnumerateFiles(publishDir, "timezone-data.o*", SearchOption.AllDirectories));
        }
    }
}
