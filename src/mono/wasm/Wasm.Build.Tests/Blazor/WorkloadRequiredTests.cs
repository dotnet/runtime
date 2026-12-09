// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.NET.Sdk.WebAssembly;
using Xunit;
using Xunit.Abstractions;

#nullable enable

namespace Wasm.Build.Tests.Blazor;

public class WorkloadRequiredTests : BlazorWasmTestBase
{
    /* Keep in sync with the relink properties in eng/native.wasm.targets and BrowserWasmApp.CoreCLR.targets.
     * The `triggerValue` here is opposite of the default used when building the runtime pack
     * and thus requires a native build.
     */
    public static (string propertyName, bool triggerValue)[] PropertiesWithTriggerValues = new[]
    {
        ("WasmEnableSIMD", false),
        ("WasmEnableExceptionHandling", false),
        ("InvariantTimezone", true),
        //("InvariantGlobalization", true), - not applicable for blazor
        ("WasmNativeStrip", false)
    };

    public WorkloadRequiredTests(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
        : base(output, buildContext)
    {
    }

    public static TheoryData<Configuration, string, bool> SettingDifferentFromValuesInRuntimePack()
    {
        TheoryData<Configuration, string, bool> data = new();

        var configs = new[] { Configuration.Debug, Configuration.Release };
        foreach (var defaultPair in PropertiesWithTriggerValues)
        {
            foreach (Configuration config in configs)
            {
                data.Add(config, $"<{defaultPair.propertyName}>{defaultPair.triggerValue}</{defaultPair.propertyName}>", true);
                data.Add(config, $"<{defaultPair.propertyName}>{!defaultPair.triggerValue}</{defaultPair.propertyName}>", false);
            }
        }

        return data;
    }

    [Theory, TestCategory("no-workload")]
    [MemberData(nameof(SettingDifferentFromValuesInRuntimePack))]
    public void WorkloadRequiredForBuild(Configuration config, string extraProperties, bool workloadNeeded)
        => CheckWorkloadRequired(config, extraProperties, workloadNeeded, publish: false);

    [Theory, TestCategory("no-workload")]
    [MemberData(nameof(SettingDifferentFromValuesInRuntimePack))]
    public void WorkloadRequiredForPublish(Configuration config, string extraProperties, bool workloadNeeded)
        => CheckWorkloadRequired(config, extraProperties, workloadNeeded, publish: true);

    public static TheoryData<Configuration, bool, bool> InvariantGlobalizationTestData(bool publish)
    {
        TheoryData<Configuration, bool, bool> data = new();
        foreach (Configuration config in new[] { Configuration.Debug, Configuration.Release })
        {
            data.Add(config, /*invariant*/ true, /*publish*/ publish);
            data.Add(config, /*invariant*/ false, /*publish*/ publish);
        }
        return data;
    }

    [Theory, TestCategory("no-workload")]
    [InlineData(Configuration.Debug)]
    [InlineData(Configuration.Release)]
    public async Task DefaultTemplate_WithoutWorkload(Configuration config)
    {
        bool checkManagedListener = config == Configuration.Debug;
        ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.BlazorBasicTestApp, "blz_no_workload");
        if (checkManagedListener)
            AddManagedListenerProbe();

        (_, string buildOutput) = BlazorBuild(info, config);
        AssertPrelinkedNativeAssets(
            buildOutput, WasmSdkBasedProjectProvider.GetMaterializedFrameworkDir(GetBuildPaths(config, forPublish: false).ObjDir),
            expectDiagnostics: true, expectSymbolMap: false);
        await RunForBuildWithDotnetRun(new BlazorRunOptions(config));

        (_, string publishOutput) = BlazorPublish(info, config, new PublishOptions(
            UseCache: false,
            AssertAppBundle: !checkManagedListener,
            ExtraMSBuildArgs: checkManagedListener ? "-p:EventSourceSupport=true -p:WasmTestSupport=false" : string.Empty));
        AssertPrelinkedNativeAssets(publishOutput, GetBuildPaths(config, forPublish: true).BinFrameworkDir,
            expectDiagnostics: false, expectSymbolMap: false);
        bool received = false;
        bool receivedDynamic = false;
        await RunForPublishWithWebServer(new BlazorRunOptions(config,
            OnConsoleMessage: checkManagedListener ? (_, message) =>
            {
                received |= message.Contains("Managed listener received: 42");
                receivedDynamic |= message.Contains("Managed listener received dynamic event: True");
            } : null));

        if (checkManagedListener)
        {
            Assert.True(received, "The production flavor did not deliver the manifest event to the managed listener.");
            Assert.True(receivedDynamic, "The production flavor did not deliver the dynamic event to the managed listener.");
        }
    }

    private void AddManagedListenerProbe()
    {
        UpdateFile("Program.cs", new Dictionary<string, string>
        {
            ["var builder"] = """
                using System.Diagnostics.Tracing;

                using (var listener = new TestListener())
                using (var source = new TestEventSource())
                {
                    listener.EnableEvents(source, EventLevel.Informational);
                    source.Message(42);
                    Console.WriteLine($"Managed listener received: {listener.Received}");
                }

                using (var listener = new TestListener())
                using (var source = new EventSource("BrowserTestDynamic"))
                {
                    listener.EnableEvents(source, EventLevel.Informational);
                    source.Write("Message", new EventSourceOptions { Level = EventLevel.Informational });
                    Console.WriteLine($"Managed listener received dynamic event: {listener.ReceivedDynamic}");
                }

                var builder
                """,
            ["await builder.Build().RunAsync();"] = """
                await builder.Build().RunAsync();

                sealed class TestEventSource : EventSource
                {
                    [Event(1)]
                    public void Message(int value) => WriteEvent(1, value);
                }

                sealed class TestListener : EventListener
                {
                    public int? Received { get; private set; }
                    public bool ReceivedDynamic { get; private set; }

                    protected override void OnEventWritten(EventWrittenEventArgs eventData)
                    {
                        if (eventData.EventId == 1 && eventData.EventSource is TestEventSource)
                            Received = (int)eventData.Payload![0]!;
                        if (eventData.EventSource.Name == "BrowserTestDynamic" && eventData.EventName == "Message")
                            ReceivedDynamic = true;
                    }
                }
                """
        });
    }

    [Theory, TestCategory("no-workload")]
    [InlineData("CheckBuild;CheckPublish", "", "", "", "true", "false")]
    [InlineData("CheckBuild;CheckPublish", "Development", "false", "", "false", "false")]
    [InlineData("CheckPublish", "", "", "all", null, null)]
    public void CoreClrNativeFlavorFollowsBuildAndPublish(
        string targets, string nativeFlavor, string enableDiagnostics, string instrumentation, string? expectedBuild, string? expectedPublish)
    {
        ProjectInfo info = CopyTestAsset(Configuration.Debug, aot: false, TestAsset.BlazorBasicTestApp, "coreclr_native_defaults",
            extraProperties: $"""
                <WasmNativeFlavor>{nativeFlavor}</WasmNativeFlavor>
                <EnableDiagnostics>{enableDiagnostics}</EnableDiagnostics>
                <WasmPerformanceInstrumentation>{instrumentation}</WasmPerformanceInstrumentation>
                """,
            insertAtEnd: """
                <Target Name="CheckBuild" DependsOnTargets="_ResolveWasmConfiguration">
                    <Message Importance="High" Text="Build diagnostics: '$(EnableDiagnostics)'" />
                </Target>
                <Target Name="CheckPublish" DependsOnTargets="_ResolveWasmPublishConfiguration">
                    <Message Importance="High" Text="Publish diagnostics: '$(EnableDiagnostics)'" />
                </Target>
                """);

        using DotNetCommand cmd = new DotNetCommand(s_buildEnv, _testOutput);
        CommandResult result = cmd.WithWorkingDirectory(_projectDir)
            .WithEnvironmentVariable("NUGET_PACKAGES", _nugetPackagesDir)
            .ExecuteWithCapturedOutput("msbuild", "-restore", $"-t:\"{targets}\"", $"-bl:{Path.Combine(info.LogPath, "native-flavor.binlog")}");

        if (expectedPublish is null)
        {
            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("WasmPerformanceInstrumentation requires EnableDiagnostics=true or WasmNativeFlavor=Development.", result.Output);
            return;
        }

        result.EnsureSuccessful();
        if (expectedBuild is not null)
            Assert.Contains($"Build diagnostics: '{expectedBuild}'", result.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Contains($"Publish diagnostics: '{expectedPublish}'", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Theory, TestCategory("no-workload")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CoreClrPrelinkedNoBuildPublishSwitchesNativeAssets(bool publishWithDiagnostics)
    {
        const string diagnosticPorts = "ws://localhost:9000,connect,nosuspend";
        const Configuration config = Configuration.Debug;
        string buildFlavor = publishWithDiagnostics ? "Production" : "Development";
        string publishFlavor = publishWithDiagnostics ? "Development" : "Production";
        ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.BlazorBasicTestApp, $"coreclr_publish_{publishFlavor}",
            extraProperties: $"""
                <WasmTestSupport>false</WasmTestSupport>
                <PublishTrimmed>false</PublishTrimmed>
                <EventSourceSupport>false</EventSourceSupport>
                <DiagnosticPorts>{diagnosticPorts}</DiagnosticPorts>
                """,
            insertAtEnd: """
                <Target Name="ReportCoreLibBuildInput" AfterTargets="_ComputeWasmBuildCandidates">
                  <ItemGroup>
                    <CoreLibBuildInput Include="@(_WasmBuildAssetCandidates)"
                                       Condition="'%(_WasmBuildAssetCandidates.Filename)%(_WasmBuildAssetCandidates.Extension)' == 'System.Private.CoreLib.dll'" />
                  </ItemGroup>
                  <Message Importance="High" Text="CoreLib build input: %(CoreLibBuildInput.FullPath)" />
                  <Message Importance="High" Text="Build ReadyToRun directory: '$(_WasmBuildPrebuiltR2RDirectory)'" />
                </Target>
                """);

        (_, string buildOutput) = BlazorBuild(info, config, new BuildOptions(AssertAppBundle: false,
            ExtraMSBuildArgs: $"-p:WasmNativeFlavor={buildFlavor} -p:WasmEmitSymbolMap={!publishWithDiagnostics}"));
        string objDir = GetBuildPaths(config, forPublish: false).ObjDir;
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(objDir, "staticwebassets.build.json")));
        string nativeJs = Assert.Single(manifest.RootElement.GetProperty("Assets").EnumerateArray()
            .Select(asset => asset.GetProperty("Identity").GetString()!)
            .Where(path => Path.GetFileName(path) == "dotnet.native.js"));
        AssertPrelinkedNativeAssets(buildOutput, Path.GetDirectoryName(nativeJs)!,
            expectDiagnostics: !publishWithDiagnostics, expectSymbolMap: !publishWithDiagnostics);

        string runtimePackDir = Assert.IsType<string>(ProjectProviderBase.TryGetRuntimePackDirFromBuildOutput(buildOutput));
        string productionCoreLib = Path.Combine(runtimePackDir, "data", "native-flavors", "production", "managed", "System.Private.CoreLib.dll");
        string selectedCoreLib = $"CoreLib build input: {productionCoreLib}";
        if (publishWithDiagnostics)
        {
            Assert.Contains(selectedCoreLib, buildOutput, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Build ReadyToRun directory: ''", buildOutput);
            await RunForBuildWithDotnetRun(new BlazorRunOptions(config));
        }
        else
        {
            Assert.DoesNotContain(selectedCoreLib, buildOutput, StringComparison.OrdinalIgnoreCase);
            if (UseWebcil)
                Assert.Matches(@"Build ReadyToRun directory: '.+[/\\]r2r[/\\]?'", buildOutput);
        }

        (_, string publishOutput) = BlazorPublish(info, config, new PublishOptions(AssertAppBundle: false, UseCache: false,
            ExtraMSBuildArgs: $"--no-build -p:PublishReadyToRun=false -p:WasmNativeFlavor={publishFlavor} -p:WasmEmitSymbolMap={publishWithDiagnostics}"));
        string frameworkDir = GetBuildPaths(config, forPublish: true).BinFrameworkDir;
        Assert.DoesNotContain("Linking CoreCLR WASM", publishOutput);
        AssertPrelinkedNativeAssets(buildOutput, frameworkDir, publishWithDiagnostics, publishWithDiagnostics);
        Assert.Empty(Directory.GetFiles(Path.Combine(frameworkDir, "..", ".."), "dotnet.diagnostics*"));
        Assert.Empty(Directory.GetFiles(Path.Combine(frameworkDir, "..", ".."), "dotnet.native*.js.symbols"));
        Assert.Equal(publishWithDiagnostics ? 1 : 0, Directory.GetFiles(frameworkDir, "dotnet.diagnostics*.js").Length);

        var bootConfig = _provider.GetBootJson(_provider.GetBootConfigPath(frameworkDir));
        var resources = Assert.IsType<AssetsData>(bootConfig.resources);
        Assert.Equal(publishWithDiagnostics, resources.jsModuleDiagnostics?.Count > 0);
        Assert.Equal(publishWithDiagnostics, resources.wasmSymbols?.Count > 0);
        string? publishedDiagnosticPorts = null;
        bootConfig.environmentVariables?.TryGetValue("DOTNET_DiagnosticPorts", out publishedDiagnosticPorts);
        Assert.Equal(publishWithDiagnostics ? diagnosticPorts : null, publishedDiagnosticPorts);
    }

    private static void AssertPrelinkedNativeAssets(string output, string frameworkDir, bool expectDiagnostics, bool expectSymbolMap)
    {
        Assert.DoesNotContain("Linking CoreCLR WASM", output);
        string runtimePackDir = ProjectProviderBase.TryGetRuntimePackDirFromBuildOutput(output)
            ?? throw new InvalidOperationException($"Could not resolve runtime pack from build output:{Environment.NewLine}{output}");
        var runtimePack = new RuntimePackAssets(runtimePackDir);
        foreach (string extension in new[] { ".wasm", ".js", ".js.symbols" })
        {
            string[] files = Directory.GetFiles(frameworkDir, $"dotnet.native*{extension}");
            if (extension == ".js.symbols" && !expectSymbolMap)
            {
                Assert.Empty(files);
                continue;
            }

            string expected = RuntimePackAssets.GetPrelinkedNativePath($"dotnet.native{extension}", expectDiagnostics);
            using FileStream actualStream = File.OpenRead(Assert.Single(files));
            Assert.Equal(SHA256.HashData(runtimePack.ReadBytes(expected)), SHA256.HashData(actualStream));
        }
    }

    [Theory, TestCategory("no-workload")]
    [InlineData(Configuration.Debug)]
    [InlineData(Configuration.Release)]
    public void NativeRef_RequiresWorkload(Configuration config)
    {
        CommandResult res = PublishForRequiresWorkloadTest(config, extraItems: "<NativeFileReference Include=\"native-lib.o\" />");
        Assert.NotEqual(0, res.ExitCode);
        Assert.Contains("following workloads must be installed: wasm-tools", res.Output);
    }

    [Theory, TestCategory("no-workload")]
    [MemberData(nameof(InvariantGlobalizationTestData), parameters: /*publish*/ false)]
    [MemberData(nameof(InvariantGlobalizationTestData), parameters: /*publish*/ true)]
    public async Task WorkloadNotRequiredForInvariantGlobalization(Configuration config, bool invariant, bool publish)
    {
        string prefix = $"props_req_workload_{(publish ? "publish" : "build")}";
        string extraProperties = invariant ? $"<InvariantGlobalization>true</InvariantGlobalization>" : "";
        ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.BlazorBasicTestApp, prefix, extraProperties: extraProperties);
        string ccText = "currentCount++;";
        // UpdateFile throws if code that is to be replaced does not exist
        UpdateFile(Path.Combine("Pages", "Counter.razor"), new Dictionary<string, string>
        {
            { ccText, $"{ccText}\nTestInvariantCulture();" },
            { "private int currentCount = 0;", $"{s_invariantCultureMethodForBlazor}" }
        });
        string counterPath = Path.Combine(_projectDir, "Pages", "Counter.razor");
        string allText = File.ReadAllText(counterPath);
        _testOutput.WriteLine($"Updated counter.razor: {allText}");

        var globalizationMode = invariant ? GlobalizationMode.Invariant : GlobalizationMode.Sharded;
        _ = publish ?
            PublishProject(info, config, new PublishOptions(GlobalizationMode: globalizationMode)) :
            BuildProject(info, config, new BuildOptions(GlobalizationMode: globalizationMode));

        BlazorRunOptions runOptions = new(config);
        RunResult result = publish ? await RunForPublishWithWebServer(runOptions) : await RunForBuildWithDotnetRun(runOptions);

        if (invariant)
        {
            Assert.Contains(result.TestOutput, m => m.Contains("Could not create es-ES culture"));
            // For invariant, we get:
            //    Could not create es-ES culture: Argument_CultureNotSupportedInInvariantMode Arg_ParamName_Name, name
            //    Argument_CultureInvalidIdentifier, es-ES
            //  .. which is expected.
            //
            // Assert.Contains("es-ES is an invalid culture identifier.", output);
            Assert.Contains(result.TestOutput, m => m.Contains("CurrentCulture.NativeName: Invariant Language (Invariant Country)"));
            Assert.All(result.TestOutput, m => Assert.DoesNotContain("es-ES: Is-LCID-InvariantCulture", m));
        }
        else
        {
            Assert.All(result.TestOutput, m => Assert.DoesNotContain("Could not create es-ES culture", m));
            Assert.All(result.TestOutput, m => Assert.DoesNotContain("invalid culture", m));
            Assert.All(result.TestOutput, m => Assert.DoesNotContain("CurrentCulture.NativeName: Invariant Language (Invariant Country)", m));
            Assert.Contains(result.TestOutput, m => m.Contains("es-ES: Is-LCID-InvariantCulture: False"));
            Assert.Contains(result.TestOutput, m => m.Contains("NativeName: espa\u00F1ol (Espa\u00F1a)"));
            // ignoring the last line of the output which prints the current culture
        }
    }

    private CommandResult PublishForRequiresWorkloadTest(Configuration config, string extraItems="", string extraProperties="")
    {
        ProjectInfo info = CopyTestAsset(
            config, aot: false, TestAsset.BlazorBasicTestApp, "needs_workload", extraProperties: extraProperties, extraItems: extraItems);

        string publishLogPath = Path.Combine(s_buildEnv.LogRootPath, info.ProjectName, $"{info.ProjectName}.binlog");
        using DotNetCommand cmd = new DotNetCommand(s_buildEnv, _testOutput);
        return cmd.WithWorkingDirectory(_projectDir)
                    .WithEnvironmentVariable("NUGET_PACKAGES", _nugetPackagesDir)
                    .ExecuteWithCapturedOutput("publish",
                                                $"-bl:{publishLogPath}",
                                                $"-p:Configuration={config}");
    }

    private void CheckWorkloadRequired(Configuration config, string extraProperties, bool workloadNeeded, bool publish)
    {
        string prefix = $"props_req_workload_{(publish ? "publish" : "build")}";
        string insertAtEnd = @"<Target Name=""StopBuildBeforeCompile"" BeforeTargets=""Compile"">
                    <Error Text=""Stopping the build"" />
            </Target>";
        ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.BlazorBasicTestApp, prefix, extraProperties: extraProperties, insertAtEnd: insertAtEnd);
        (string _, string output) = publish ?
            PublishProject(info, config, new PublishOptions(ExpectSuccess: false)) :
            BuildProject(info, config, new BuildOptions(ExpectSuccess: false));

        if (workloadNeeded)
        {
            Assert.Contains("following workloads must be installed: wasm-tools", output);
            Assert.DoesNotContain("error : Stopping the build", output);
        }
        else
        {
            Assert.DoesNotContain("following workloads must be installed: wasm-tools", output);
            Assert.Contains("error : Stopping the build", output);
        }
    }

    private static string s_invariantCultureMethodForBlazor = """
        private int currentCount = 0;
        public int TestInvariantCulture()
        {
            // https://github.com/dotnet/runtime/blob/main/docs/design/features/globalization-invariant-mode.md#cultures-and-culture-data
            try
            {
                System.Globalization.CultureInfo culture = new ("es-ES", false);
                System.Console.WriteLine($"TestOutput -> es-ES: Is-LCID-InvariantCulture: {culture.LCID == System.Globalization.CultureInfo.InvariantCulture.LCID}, NativeName: {culture.NativeName}");
            }
            catch (System.Globalization.CultureNotFoundException cnfe)
            {
                System.Console.WriteLine($"TestOutput -> Could not create es-ES culture: {cnfe.Message}");
            }

            System.Console.WriteLine($"TestOutput -> CurrentCulture.NativeName: {System.Globalization.CultureInfo.CurrentCulture.NativeName}");
            return 42;
        }
    """;
}
