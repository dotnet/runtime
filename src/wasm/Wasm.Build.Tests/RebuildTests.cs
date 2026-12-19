// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.NET.Sdk.WebAssembly;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;
using SL = Microsoft.Build.Logging.StructuredLogger;

#nullable enable

namespace Wasm.Build.Tests
{
    public class RebuildTests : WasmTemplateTestsBase
    {
        public RebuildTests(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
            : base(output, buildContext)
        {
        }

        [Theory]
        [BuildAndRun(aot: false, config: Configuration.Debug)]
        public async Task NoOpRebuild(Configuration config, bool aot)
        {
            ProjectInfo info = CopyTestAsset(config, aot, TestAsset.WasmBasicTestApp, "rebuild");
            UpdateFile(Path.Combine("Common", "Program.cs"), s_mainReturns42);
            PublishProject(info, config);

            BrowserRunOptions runOptions = new(config, TestScenario: "DotnetRun", ExpectedExitCode: 42);
            await RunForPublishWithWebServer(runOptions);

            if (!_buildContext.TryGetBuildFor(info, out BuildResult? result))
                throw new XunitException($"Test bug: could not get the build result in the cache");

            File.Move(result!.LogFile, Path.ChangeExtension(result.LogFile!, ".first.binlog"));

            // artificial delay to have new enough timestamps
            await Task.Delay(5000);

            _testOutput.WriteLine($"{Environment.NewLine}Rebuilding with no changes ..{Environment.NewLine}");

            // no-op Rebuild
            PublishProject(info, config, new PublishOptions(UseCache: false));
            await RunForPublishWithWebServer(runOptions);
        }

        [Theory]
        [InlineData(Configuration.Debug)]
        [InlineData(Configuration.Release)]
        public void IncrementalPublish_NoChanges_SkipsBootJson(Configuration config)
        {
            ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.WasmBasicTestApp, "incremental_pub_noop");
            UpdateFile(Path.Combine("Common", "Program.cs"), s_mainReturns42);

            (_, string firstBinlog) = BuildProjectWithoutAssert(config, info.ProjectName, new PublishOptions(Label: "first"));
            _testOutput.WriteLine($"First publish binlog: {firstBinlog}");

            // no-op publish
            (_, string secondBinlog) = BuildProjectWithoutAssert(config, info.ProjectName, new PublishOptions(UseCache: false, Label: "second"));
            _testOutput.WriteLine($"Second publish binlog: {secondBinlog}");

            AssertTargetSkipped(secondBinlog, "GeneratePublishWasmBootJson");
        }

        [Fact]
        public void IncrementalPublish_NativeRelink_TrimsOnce()
        {
            Configuration config = Configuration.Release;
            ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.WasmBasicTestApp, "incremental_pub_relink",
                extraProperties: "<WasmBuildNative>true</WasmBuildNative>");
            UpdateFile(Path.Combine("Common", "Program.cs"), s_mainReturns42);

            // The nested native publish trims into the same directory as the outer publish,
            // so it must resolve the same feature switches and reuse the trimmed assemblies.
            (_, string firstBinlog) = BuildProjectWithoutAssert(config, info.ProjectName, new PublishOptions(Label: "first"));
            _testOutput.WriteLine($"First publish binlog: {firstBinlog}");
            Assert.Equal(1, CountExecutedTasks(firstBinlog, "ILLink"));

            (_, string secondBinlog) = BuildProjectWithoutAssert(config, info.ProjectName, new PublishOptions(UseCache: false, Label: "second"));
            _testOutput.WriteLine($"Second publish binlog: {secondBinlog}");
            Assert.Equal(0, CountExecutedTasks(secondBinlog, "ILLink"));
        }

        [Theory]
        [InlineData(Configuration.Debug)]
        [InlineData(Configuration.Release)]
        public void IncrementalPublish_SourceChange_RunsBootJson(Configuration config)
        {
            ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.WasmBasicTestApp, "incremental_pub_src");
            UpdateFile(Path.Combine("Common", "Program.cs"), s_mainReturns42);

            BuildProjectWithoutAssert(config, info.ProjectName, new PublishOptions(Label: "first"));
            string linkedDir = Path.Combine(GetObjDir(config), "linked");
            string[] firstLinkedAssemblies = Directory.GetFiles(linkedDir, "*.dll").Order(StringComparer.Ordinal).ToArray();
            Assert.NotEmpty(firstLinkedAssemblies);

            // modify app source to trigger recompilation
            string programPath = Path.Combine(_projectDir, "Common", "Program.cs");
            File.AppendAllText(programPath, Environment.NewLine + "// incremental publish trigger");

            (_, string secondBinlog) = BuildProjectWithoutAssert(config, info.ProjectName, new PublishOptions(UseCache: false, Label: "second"));
            _testOutput.WriteLine($"Second publish binlog: {secondBinlog}");

            AssertTargetRan(secondBinlog, "GeneratePublishWasmBootJson");
            Assert.Equal(firstLinkedAssemblies, Directory.GetFiles(linkedDir, "*.dll").Order(StringComparer.Ordinal).ToArray());
        }

        [Theory, TestCategory("no-workload")]
        [InlineData(Configuration.Release)]
        public async Task IncrementalPublish_TrimmedClosureChanges(Configuration config)
        {
            ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.WasmBasicTestApp, "incremental_pub_closure",
                extraProperties: """
                    <PublishTrimmed>true</PublishTrimmed>
                    <PublishReadyToRun>false</PublishReadyToRun>
                    <WasmFingerprintAssets>true</WasmFingerprintAssets>
                    """,
                extraItems: """
                    <Compile Remove="**/*.cs" />
                    <Compile Include="Common/*.cs" />
                    <ProjectReference Remove="@(ProjectReference)" />
                    """);
            // This minimal app has no managed JavaScript exports.
            UpdateFile(Path.Combine("wwwroot", "main.js"), new Dictionary<string, string>
            {
                ["const exports = await getAssemblyExports(config.mainAssemblyName);"] = "const exports = {};"
            });
            string programPath = Path.Combine("Common", "Program.cs");
            string linkedDir = Path.Combine(GetObjDir(config), "linked");
            string frameworkDir = GetBinFrameworkDir(config, forPublish: true);
            WasmSdkBasedProjectProvider provider = GetProvider<WasmSdkBasedProjectProvider>();
            int iteration = 0;

            foreach ((bool useConsole, bool changeSource) in new[] { (false, true), (true, true), (true, false), (false, true) })
            {
                if (changeSource)
                {
                    UpdateFile(programPath, useConsole
                        ? s_mainReturns42.Replace("return 42;", """TestOutput.WriteLine("Closure grew"); return 42;""")
                        : s_mainReturns42);
                }

                if (useConsole && changeSource)
                    PublishWithVisualStudioMsBuild(info, config);
                else
                    PublishProject(info, config, new PublishOptions(UseCache: false, Label: $"closure_{iteration}"));
                iteration++;

                Assert.Equal(useConsole, File.Exists(Path.Combine(linkedDir, "System.Console.dll")));
                // Old fingerprinted boot scripts can remain in the publish directory.
                BootJsonData boot = provider.GetBootJson(Path.Combine(GetObjDir(config), "publish.dotnet.js"));
                AssetsData assets = Assert.IsType<AssetsData>(boot.resources);
                GeneralAsset[] assemblies = [.. assets.coreAssembly, .. assets.assembly];
                string[] expected = Directory.GetFiles(linkedDir, "*.dll")
                    .Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal).ToArray()!;
                string[] actual = assemblies.Select(a => Path.GetFileNameWithoutExtension(a.virtualPath))
                    .Order(StringComparer.Ordinal).ToArray()!;
                Assert.Equal(expected, actual);
                foreach (GeneralAsset assembly in assemblies)
                    Assert.True(File.Exists(Path.Combine(frameworkDir, assembly.name)), $"Missing published assembly: {assembly.name}");

                RunResult result = await RunForPublishWithWebServer(new BrowserRunOptions(config, TestScenario: "DotnetRun", ExpectedExitCode: 42));
                if (useConsole)
                    Assert.Contains("Closure grew", result.TestOutput);
            }
        }

        [Theory, TestCategory("no-workload")]
        [InlineData(Configuration.Release)]
        public void Publish_RecoveredAssetsPreserveMetadata(Configuration config)
        {
            ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.WasmBasicTestApp, "publish_recovered_assets",
                extraProperties: """
                    <PublishTrimmed>true</PublishTrimmed>
                    <PublishReadyToRun>false</PublishReadyToRun>
                    <WasmEnableWebcil>false</WasmEnableWebcil>
                    <WasmFingerprintAssets>true</WasmFingerprintAssets>
                    """,
                extraItems: """
                    <FingerprintPatterns Include="SatelliteAssemblies" Pattern="*.resources.dll" Expression="#[_{fingerprint}]!" />
                    <None Include="plugins/Plugin.dll" CopyToPublishDirectory="PreserveNewest" />
                    <None Include="libs/decoder.wasm" CopyToPublishDirectory="PreserveNewest" />
                    """);

            // Simulate an assembly that the current linker output adds to an earlier trimmed closure.
            string projectPath = Path.Combine(_projectDir, "WasmBasicTestApp.csproj");
            string projectContents = File.ReadAllText(projectPath);
            int projectEnd = projectContents.LastIndexOf("</Project>", StringComparison.Ordinal);
            Assert.True(projectEnd >= 0, "Could not find the end of the test project file.");
            projectContents = projectContents.Insert(projectEnd, """
                <Target Name="_AddRecoveredPublishCandidates" BeforeTargets="ProcessPublishFilesForWasm">
                  <PropertyGroup>
                    <_TestLinkedDir>$(IntermediateLinkDir)</_TestLinkedDir>
                    <_TestLinkedDir Condition="'$(_TestLinkedDir)' == ''">$(IntermediateOutputPath)linked/</_TestLinkedDir>
                  </PropertyGroup>
                  <Copy SourceFiles="$(MSBuildProjectDirectory)/publish-candidates/TestAssembly.dll" DestinationFolder="$(_TestLinkedDir)" />
                  <ItemGroup>
                    <ResolvedFileToPublish Include="$(_TestLinkedDir)TestAssembly.dll">
                      <RelativePath>TestAssembly.dll</RelativePath>
                      <CopyToPublishDirectory>PreserveNewest</CopyToPublishDirectory>
                    </ResolvedFileToPublish>
                    <ResolvedFileToPublish Include="$(MSBuildProjectDirectory)/publish-candidates/fr/TestAssembly.resources.dll">
                      <RelativePath>TestAssembly.resources.dll</RelativePath>
                      <Culture>fr</Culture>
                      <CopyToPublishDirectory>PreserveNewest</CopyToPublishDirectory>
                    </ResolvedFileToPublish>
                    <ResolvedFileToPublish Include="$(MSBuildProjectDirectory)/publish-candidates/de/TestAssembly.resources.dll">
                      <RelativePath>TestAssembly.resources.dll</RelativePath>
                      <DestinationSubDirectory>de\</DestinationSubDirectory>
                      <CopyToPublishDirectory>PreserveNewest</CopyToPublishDirectory>
                    </ResolvedFileToPublish>
                    <ResolvedFileToPublish Include="$(MSBuildProjectDirectory)/publish-candidates/ordinary-native.wasm">
                      <RelativePath>_framework/ordinary-native.wasm</RelativePath>
                      <AssetType>native</AssetType>
                      <CopyToPublishDirectory>PreserveNewest</CopyToPublishDirectory>
                    </ResolvedFileToPublish>
                  </ItemGroup>
                </Target>
                """);
            File.WriteAllText(projectPath, projectContents);

            string candidatesDir = Path.Combine(_projectDir, "publish-candidates");
            Directory.CreateDirectory(Path.Combine(candidatesDir, "fr"));
            Directory.CreateDirectory(Path.Combine(candidatesDir, "de"));
            Directory.CreateDirectory(Path.Combine(_projectDir, "plugins"));
            Directory.CreateDirectory(Path.Combine(_projectDir, "libs"));
            File.WriteAllText(Path.Combine(candidatesDir, "TestAssembly.dll"), "assembly");
            File.WriteAllText(Path.Combine(candidatesDir, "fr", "TestAssembly.resources.dll"), "fr resources");
            File.WriteAllText(Path.Combine(candidatesDir, "de", "TestAssembly.resources.dll"), "de resources");
            File.WriteAllText(Path.Combine(candidatesDir, "ordinary-native.wasm"), "native wasm");
            File.WriteAllText(Path.Combine(_projectDir, "plugins", "Plugin.dll"), "plugin content");
            File.WriteAllText(Path.Combine(_projectDir, "libs", "decoder.wasm"), "decoder content");

            // The synthetic DLL-only fixture doesn't match the lane's WebCIL bundle layout.
            PublishProject(info, config, new PublishOptions(UseCache: false, AssertAppBundle: false, Label: "recovered_assets"));

            string publishDir = Path.Combine(GetBuildPaths(config, forPublish: true).BinDir, "publish");
            string frameworkDir = GetBinFrameworkDir(config, forPublish: true);
            List<string> failures = [];
            if (Directory.GetFiles(frameworkDir, "TestAssembly*.dll").Length != 1)
                failures.Add("The assembly added by the linker output was not recovered into the framework directory.");
            if (!File.Exists(Path.Combine(publishDir, "_framework", "ordinary-native.wasm")))
                failures.Add("The native WebAssembly publish item was removed.");
            foreach (string content in new[] { Path.Combine("plugins", "Plugin.dll"), Path.Combine("libs", "decoder.wasm") })
            {
                if (!File.Exists(Path.Combine(publishDir, content)))
                    failures.Add($"Ordinary publish content '{content}' was not published at its configured path.");
                string name = Path.GetFileNameWithoutExtension(content);
                if (Directory.GetFiles(frameworkDir, $"{name}*").Length != 0)
                    failures.Add($"Ordinary publish content '{content}' was moved into the framework directory.");
            }

            string objDir = GetObjDir(config);
            string manifestPath = Path.Combine(objDir, "staticwebassets.publish.json");
            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            foreach (string culture in new[] { "fr", "de" })
            {
                string cultureDir = Path.Combine(frameworkDir, culture);
                string[] satellitePaths = Directory.Exists(cultureDir)
                    ? Directory.GetFiles(cultureDir, "TestAssembly*.resources.dll")
                    : [];
                if (satellitePaths.Length != 1)
                    failures.Add($"Expected one recovered satellite in '{cultureDir}', found {satellitePaths.Length}.");
                else if (!Path.GetFileName(satellitePaths[0]).Contains("_", StringComparison.Ordinal))
                    failures.Add($"The custom fingerprint pattern was not applied to '{satellitePaths[0]}'.");

                // Recovered pass-through files must have a per-project identity, so hosted clients can't collide.
                string[] identities = manifest.RootElement.GetProperty("Assets").EnumerateArray()
                    .Where(a => a.GetProperty("RelativePath").GetString()!.StartsWith($"_framework/{culture}/TestAssembly", StringComparison.Ordinal))
                    .Select(a => a.GetProperty("Identity").GetString()!)
                    .ToArray();
                if (identities.Length != 1 || !Path.GetFullPath(identities[0]).StartsWith(Path.GetFullPath(objDir), StringComparison.Ordinal))
                    failures.Add($"Expected one per-project identity for the '{culture}' satellite, found: {string.Join(", ", identities)}.");
            }

            Assert.Empty(failures);
        }

        private void PublishWithVisualStudioMsBuild(ProjectInfo info, Configuration config)
        {
            string binlogPath = Path.Combine(_logPath, $"{info.ProjectName}-visual-studio-publish.binlog");
            using var command = new DotNetCommand(s_buildEnv, _testOutput);
            command.WithWorkingDirectory(_projectDir)
                .WithEnvironmentVariable("NUGET_PACKAGES", _nugetPackagesDir)
                .ExecuteWithCapturedOutput(
                    "msbuild", "-t:Publish", $"-p:Configuration={config}",
                    "-p:CompressionEnabled=false", "-p:WasmEnableHotReload=false",
                    "-p:BuildingInsideVisualStudio=true", "-p:WasmBuildOnlyAfterPublish=true",
                    "-nr:false", $"-bl:{binlogPath}")
                .EnsureSuccessful();
        }

        [Theory]
        [InlineData(Configuration.Debug)]
        [InlineData(Configuration.Release)]
        public void IncrementalBuild_NoChanges_SkipsWebcilAndBootJson(Configuration config)
        {
            ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.WasmBasicTestApp, "incremental_noop");
            UpdateFile(Path.Combine("Common", "Program.cs"), s_mainReturns42);

            (_, string firstBinlog) = BuildProjectWithoutAssert(config, info.ProjectName, new BuildOptions(Label: "first"));
            _testOutput.WriteLine($"First build binlog: {firstBinlog}");

            // no-op rebuild
            (_, string secondBinlog) = BuildProjectWithoutAssert(config, info.ProjectName, new BuildOptions(UseCache: false, Label: "second"));
            _testOutput.WriteLine($"Second build binlog: {secondBinlog}");

            if (UseWebcil)
                AssertTargetSkipped(secondBinlog, "_ConvertBuildDllsToWebcil");
            AssertTargetSkipped(secondBinlog, "_WriteBuildWasmBootJsonFile");
        }

        [Theory]
        [InlineData(Configuration.Debug)]
        [InlineData(Configuration.Release)]
        public void IncrementalBuild_SourceChange_RunsWebcilForAppOnly(Configuration config)
        {
            ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.WasmBasicTestApp, "incremental_src");
            UpdateFile(Path.Combine("Common", "Program.cs"), s_mainReturns42);

            BuildProjectWithoutAssert(config, info.ProjectName, new BuildOptions(Label: "first"));

            // modify app source to trigger recompilation
            string programPath = Path.Combine(_projectDir, "Common", "Program.cs");
            File.AppendAllText(programPath, Environment.NewLine + "// incremental rebuild trigger");

            (_, string secondBinlog) = BuildProjectWithoutAssert(config, info.ProjectName, new BuildOptions(UseCache: false, Label: "second"));
            _testOutput.WriteLine($"Second build binlog: {secondBinlog}");

            // Boot JSON target must run because the app assembly changed
            AssertTargetRan(secondBinlog, "_WriteBuildWasmBootJsonFile");

            if (UseWebcil)
            {
                // Webcil conversion target must run because the app assembly changed
                AssertTargetRan(secondBinlog, "_ConvertBuildDllsToWebcil");

                // Only the app assembly should have been re-converted (not framework DLLs)
                var convertedFiles = GetConvertedWebcilFiles(secondBinlog);
                _testOutput.WriteLine($"Webcil-converted files: {string.Join(", ", convertedFiles)}");
                Assert.Single(convertedFiles);
                Assert.Contains(convertedFiles, f => f.Contains(info.ProjectName, StringComparison.OrdinalIgnoreCase));
            }
        }

        [Theory]
        [InlineData(Configuration.Release)]
        public void IncrementalBuild_NoChanges_SkipsWebcilAndBootJson_AOT(Configuration config)
        {
            ProjectInfo info = CopyTestAsset(config, aot: true, TestAsset.WasmBasicTestApp, "incremental_aot_noop");
            UpdateFile(Path.Combine("Common", "Program.cs"), s_mainReturns42);

            (_, string firstBinlog) = BuildProjectWithoutAssert(config, info.ProjectName, new PublishOptions(AOT: true, Label: "first"));
            _testOutput.WriteLine($"First publish binlog: {firstBinlog}");

            // no-op publish
            (_, string secondBinlog) = BuildProjectWithoutAssert(config, info.ProjectName, new PublishOptions(AOT: true, UseCache: false, Label: "second"));
            _testOutput.WriteLine($"Second publish binlog: {secondBinlog}");

            AssertTargetSkipped(secondBinlog, "GeneratePublishWasmBootJson");
        }

        [Theory]
        [InlineData(Configuration.Debug)]
        [InlineData(Configuration.Release)]
        public void IncrementalBuild_PropertyChange_RunsBootJson(Configuration config)
        {
            ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.WasmBasicTestApp, "incremental_prop");
            UpdateFile(Path.Combine("Common", "Program.cs"), s_mainReturns42);

            (_, string firstBinlog) = BuildProjectWithoutAssert(config, info.ProjectName, new BuildOptions(Label: "first"));
            _testOutput.WriteLine($"First build binlog: {firstBinlog}");

            // rebuild with a property-only change (no source changes)
            (_, string secondBinlog) = BuildProjectWithoutAssert(config, info.ProjectName, new BuildOptions(UseCache: false, Label: "second", ExtraMSBuildArgs: "-p:WasmDebugLevel=-1"));
            _testOutput.WriteLine($"Second build binlog: {secondBinlog}");

            // boot JSON must be regenerated because WasmDebugLevel changed (tracked via stamp file)
            AssertTargetRan(secondBinlog, "_WriteBuildWasmBootJsonFile");

            // webcil conversion should be skipped — no assembly changes
            if (UseWebcil)
                AssertTargetSkipped(secondBinlog, "_ConvertBuildDllsToWebcil");
        }

		[Theory, TestCategory("no-workload")]
		[InlineData(false)]
		[InlineData(true)]
		public void IncrementalIntegrityCheckConfiguration(bool publish)
		{
			Configuration config = Configuration.Debug;
			ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.WasmBasicTestApp, "incremental_integrity",
				extraProperties: "<PublishTrimmed>false</PublishTrimmed>");
			int iteration = 0;
			foreach (bool enableIntegrityCheck in new[] { true, false, true })
			{
				string args = $"-p:WasmEnableIntegrityCheck={enableIntegrityCheck.ToString().ToLowerInvariant()}";
				string label = $"integrity_{iteration++}";
				(_, string binlog) = publish
					? BuildProjectWithoutAssert(config, info.ProjectName, new PublishOptions(UseCache: false, ExtraMSBuildArgs: args, Label: label))
					: BuildProjectWithoutAssert(config, info.ProjectName, new BuildOptions(UseCache: false, ExtraMSBuildArgs: args, Label: label));
				AssertTargetRan(binlog, publish ? "GeneratePublishWasmBootJson" : "_WriteBuildWasmBootJsonFile");
				AssertWasmEndpointIntegrity(config, publish);
				string frameworkDir = GetBinFrameworkDir(config, forPublish: publish);
				string bootPath;
				if (publish)
				{
					string wwwroot = Path.GetFullPath(Path.Combine(frameworkDir, ".."));
					string html = File.ReadAllText(Path.Combine(wwwroot, "index.html"));
					Match importMapMatch = Regex.Match(html, """<script type="importmap">(?<json>.*?)</script>""", RegexOptions.Singleline);
					Assert.True(importMapMatch.Success, "The app's import map was not emitted.");
					using JsonDocument importMap = JsonDocument.Parse(importMapMatch.Groups["json"].Value);
					string bootUrl = Assert.IsType<string>(importMap.RootElement.GetProperty("imports").GetProperty("./_framework/dotnet.js").GetString());
					bool hasIntegrity = importMap.RootElement.TryGetProperty("integrity", out JsonElement integrity)
						&& integrity.TryGetProperty(bootUrl, out _);
					Assert.True(hasIntegrity, "The import map must retain integrity when fetch integrity checks are disabled.");
					bootPath = Path.GetFullPath(Path.Combine(wwwroot, bootUrl));
				}
				else
				{
					bootPath = GetProvider<WasmSdkBasedProjectProvider>().GetBootConfigPath(frameworkDir);
				}
				using JsonDocument document = JsonDocument.Parse(ProjectProviderBase.GetBootJsonContent(bootPath));
				Assert.Equal(!enableIntegrityCheck, document.RootElement.GetProperty("disableIntegrityCheck").GetBoolean());
			}
		}

        private static void AssertTargetSkipped(string binlogPath, string targetName)
        {
            var build = SL.BinaryLog.ReadBuild(binlogPath);
            SL.BuildAnalyzer.AnalyzeBuild(build);

            bool found = false;
            bool skipped = false;
            build.VisitAllChildren<SL.Target>(t =>
            {
                if (t.Name == targetName)
                {
                    found = true;
                    if (t.Children.OfType<SL.Message>().Any(m =>
                        m.Text is not null && m.Text.Contains("Skipping target")))
                    {
                        skipped = true;
                    }
                }
            });

            Assert.True(found, $"Target '{targetName}' was not found in the binlog '{binlogPath}'.");
            Assert.True(skipped, $"Target '{targetName}' was expected to be skipped but it ran.");
        }

        private static void AssertTargetRan(string binlogPath, string targetName)
        {
            var build = SL.BinaryLog.ReadBuild(binlogPath);
            SL.BuildAnalyzer.AnalyzeBuild(build);

            bool found = false;
            bool ran = false;
            build.VisitAllChildren<SL.Target>(t =>
            {
                if (t.Name == targetName)
                {
                    found = true;
                    if (t.Children.OfType<SL.Message>().Any(m =>
                        m.Text is not null && m.Text.Contains("Building target")))
                    {
                        ran = true;
                    }
                }
            });

            Assert.True(found, $"Target '{targetName}' was not found in the binlog '{binlogPath}'.");
            Assert.True(ran, $"Target '{targetName}' was expected to run but it was skipped.");
        }

        private static int CountExecutedTasks(string binlogPath, string taskName)
        {
            var build = SL.BinaryLog.ReadBuild(binlogPath);
            SL.BuildAnalyzer.AnalyzeBuild(build);

            int count = 0;
            build.VisitAllChildren<SL.Task>(t =>
            {
                if (t.Name == taskName)
                    count++;
            });
            return count;
        }

        private static List<string> GetConvertedWebcilFiles(string binlogPath)
        {
            var build = SL.BinaryLog.ReadBuild(binlogPath);
            SL.BuildAnalyzer.AnalyzeBuild(build);

            var converted = new List<string>();
            build.VisitAllChildren<SL.Target>(t =>
            {
                if (t.Name != "_ConvertBuildDllsToWebcil")
                    return;

                foreach (var child in t.Children)
                {
                    if (child is not SL.Task { Name: "ConvertDllsToWebcil" } convertTask)
                        continue;

                    convertTask.VisitAllChildren<SL.Message>(m =>
                    {
                        if (m.Text is not null && m.Text.StartsWith("Converting to Webcil:"))
                            converted.Add(m.Text);
                    });
                }
            });

            return converted;
        }
    }
}
