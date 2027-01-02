// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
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

    [Fact, TestCategory("no-workload")]
    public async Task DefaultTemplate_WithoutWorkload()
    {
        const Configuration config = Configuration.Debug;
        ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.BlazorBasicTestApp, "blz_no_workload");
        File.Copy(Path.Combine(BuildEnvironment.TestAssetsPath, "BlazorProbes", "ManagedListenerProbe.cs"),
            Path.Combine(_projectDir, "ManagedListenerProbe.cs"));
        UpdateFile("Program.cs", new Dictionary<string, string>
        {
            ["var builder"] = "ManagedListenerProbe.Run();\n\nvar builder"
        });

        (_, string buildOutput) = BlazorBuild(info, config);
        AssertPrelinkedNativeAssets(
            buildOutput, WasmSdkBasedProjectProvider.GetMaterializedFrameworkDir(GetBuildPaths(config, forPublish: false).ObjDir),
            expectDiagnostics: true, expectSymbolMap: false);
        await RunForBuildWithDotnetRun(new BlazorRunOptions(config));

        (_, string publishOutput) = BlazorPublish(info, config, new PublishOptions(
            UseCache: false,
            ExtraMSBuildArgs: "-p:EventSourceSupport=true"));
        RuntimePackAssets runtimePack = AssertPrelinkedNativeAssets(publishOutput, GetBuildPaths(config, forPublish: true).BinFrameworkDir,
            expectDiagnostics: true, expectSymbolMap: false);
        const string SymbolMap = "dotnet.native.js.symbols";
        string productionSymbols = Encoding.UTF8.GetString(runtimePack.ReadBytes(RuntimePackAssets.GetPrelinkedNativePath(SymbolMap, diagnostics: false)));
        string developmentSymbols = Encoding.UTF8.GetString(runtimePack.ReadBytes(RuntimePackAssets.GetPrelinkedNativePath(SymbolMap, diagnostics: true)));
        Assert.DoesNotContain("BulkTypeEventLogger", productionSymbols, StringComparison.Ordinal);
        Assert.Contains("BulkTypeEventLogger", developmentSymbols, StringComparison.Ordinal);
        Assert.DoesNotContain("ds_ipc_stream_write", productionSymbols, StringComparison.Ordinal);
        Assert.Contains("ds_ipc_stream_write", developmentSymbols, StringComparison.Ordinal);

        using var productionCoreLib = new PEReader(new MemoryStream(runtimePack.ReadBytes("data/native-flavors/production/System.Private.CoreLib.dll")));
        MetadataReader metadata = productionCoreLib.GetMetadataReader();
        string[] tracingTypes = metadata.TypeDefinitions.Select(metadata.GetTypeDefinition)
            .Where(type => metadata.StringComparer.Equals(type.Namespace, "System.Diagnostics.Tracing"))
            .Select(type => metadata.GetString(type.Name))
            .ToArray();
        Assert.DoesNotContain("EventPipeMetadataGenerator", tracingTypes);
        Assert.DoesNotContain("TraceLoggingEventHandleTable", tracingTypes);
        Assert.DoesNotContain("ActivityTracker", tracingTypes);
        Assert.DoesNotContain("TypeAnalysis", tracingTypes);
        Assert.DoesNotContain(metadata.MethodDefinitions, handle =>
            metadata.StringComparer.Equals(metadata.GetMethodDefinition(handle).Name, "CreateManifestString"));

        bool received = false;
        bool receivedDynamic = false;
        bool preservedActivityId = false;
        await RunForPublishWithWebServer(new BlazorRunOptions(config,
            OnConsoleMessage: (_, message) =>
            {
                received |= message.Contains("Managed listener received: 42");
                receivedDynamic |= message.Contains("Managed listener received dynamic event: True");
                preservedActivityId |= message.Contains("Managed listener preserved activity ID: True");
            }));

        Assert.True(received, "The published app did not deliver the manifest event to the managed listener.");
        Assert.True(receivedDynamic, "The published app did not deliver the dynamic event to the managed listener.");
        Assert.True(preservedActivityId, "The published app did not preserve the managed event's activity ID.");
    }

    [Theory, TestCategory("no-workload")]
    [InlineData(Configuration.Release, "CheckBuild;CheckPublish", "", "", "", "true", "false", true)]
    [InlineData(Configuration.Debug, "CheckBuild;CheckPublish", "Production", "", "", "false", "false", true)]
    [InlineData(Configuration.Debug, "CheckBuild;CheckPublish", "Development", "false", "", "false", "false", true)]
    [InlineData(Configuration.Debug, "CheckBuild;CheckPublish", "", "true", "", "true", "true", true)]
    [InlineData(Configuration.Debug, "CheckBuild;CheckPublish", "", "true", "", "true", "true", false)]
    [InlineData(Configuration.Debug, "CheckPublish", "", "", "all", null, null, false)]
    public void CoreClrNativeFlavorFollowsBuildAndPublish(
        Configuration config, string targets, string nativeFlavor, string eventSourceSupport, string instrumentation, string? expectedBuild, string? expectedPublish, bool setDiagnosticPorts)
    {
        const string diagnosticPorts = "ws://localhost:9000,connect,nosuspend";
        ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.BlazorBasicTestApp, "coreclr_native_defaults",
            extraProperties: $"""
                <WasmNativeFlavor>{nativeFlavor}</WasmNativeFlavor>
                {(eventSourceSupport == "" ? "" : $"<EventSourceSupport>{eventSourceSupport}</EventSourceSupport>")}
                <WasmPerformanceInstrumentation>{instrumentation}</WasmPerformanceInstrumentation>
                {(setDiagnosticPorts ? $"<DiagnosticPorts>{diagnosticPorts}</DiagnosticPorts>" : "")}
                """,
            insertAtEnd: """
                <Target Name="CheckBuild" DependsOnTargets="_ResolveWasmConfiguration;_ResolveWasmDiagnosticPorts">
                    <PropertyGroup>
                        <BuildDiagnostics>$(_WasmBuildEnableDiagnostics)</BuildDiagnostics>
                        <BuildDiagnosticPorts>@(_WasmBuildDiagnosticPorts->'%(Value)')</BuildDiagnosticPorts>
                    </PropertyGroup>
                </Target>
                <Target Name="CheckPublish" DependsOnTargets="_ResolveWasmPublishConfiguration;_ResolveWasmDiagnosticPorts">
                    <PropertyGroup>
                        <PublishDiagnostics>$(_WasmPublishEnableDiagnostics)</PublishDiagnostics>
                        <PublishDiagnosticPorts>@(_WasmPublishDiagnosticPorts->Count())</PublishDiagnosticPorts>
                        <PublishDiagnosticPortsValue>@(_WasmPublishDiagnosticPorts->'%(Value)')</PublishDiagnosticPortsValue>
                    </PropertyGroup>
                </Target>
                """);

        StringBuilder stdout = new();
        using DotNetCommand cmd = new DotNetCommand(s_buildEnv, _testOutput);
        CommandResult result = cmd.WithWorkingDirectory(_projectDir)
            .WithEnvironmentVariable("NUGET_PACKAGES", _nugetPackagesDir)
            .WithOutputDataReceived(line => stdout.AppendLine(line))
            .ExecuteWithCapturedOutput("msbuild", "-restore", $"-p:Configuration={config}", $"-t:\"{targets}\"",
                "-getProperty:BuildDiagnostics,PublishDiagnostics,BuildDiagnosticPorts,PublishDiagnosticPorts,PublishDiagnosticPortsValue",
                $"-bl:{Path.Combine(info.LogPath, "native-flavor.binlog")}");

        if (expectedPublish is null)
        {
            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("WasmPerformanceInstrumentation requires EventSourceSupport=true.", result.Output);
            return;
        }

        result.EnsureSuccessful();
        using JsonDocument document = JsonDocument.Parse(stdout.ToString());
        JsonElement properties = document.RootElement.GetProperty("Properties");
        Assert.Equal(expectedBuild, properties.GetProperty("BuildDiagnostics").GetString(), ignoreCase: true);
        Assert.Equal(expectedPublish, properties.GetProperty("PublishDiagnostics").GetString(), ignoreCase: true);
        Assert.Equal(expectedBuild == "true" && setDiagnosticPorts ? diagnosticPorts : "", properties.GetProperty("BuildDiagnosticPorts").GetString());
        bool expectPublishPort = expectedPublish == "true" && setDiagnosticPorts;
        Assert.Equal(expectPublishPort ? "1" : "0", properties.GetProperty("PublishDiagnosticPorts").GetString());
        Assert.Equal(expectPublishPort ? diagnosticPorts : "", properties.GetProperty("PublishDiagnosticPortsValue").GetString());
    }

    [Theory, TestCategory("no-workload")]
    [InlineData(false, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void CoreClrPrelinkedNoBuildPublishSwitchesNativeAssets(bool publishWithDiagnostics, bool requestHotReload, bool trim)
    {
        const string diagnosticPorts = "ws://localhost:9000,connect,nosuspend";
        const Configuration config = Configuration.Debug;
        string publishFlavor = trim ? "Production" : "Development";
        ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.BlazorBasicTestApp, $"coreclr_publish_{publishFlavor}",
            extraProperties: $"""
                <WasmTestSupport>false</WasmTestSupport>
                <PublishTrimmed>{trim}</PublishTrimmed>
                <WasmBuildNative>false</WasmBuildNative>
                <PublishReadyToRun>false</PublishReadyToRun>
                <DiagnosticPorts>{diagnosticPorts}</DiagnosticPorts>
                """);

        (_, string buildOutput) = BlazorBuild(info, config, new BuildOptions(AssertAppBundle: false,
            ExtraMSBuildArgs: $"-p:EventSourceSupport={!publishWithDiagnostics} -p:WasmEmitSymbolMap={!publishWithDiagnostics}"));
        string objDir = GetBuildPaths(config, forPublish: false).ObjDir;
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(objDir, "staticwebassets.build.json")));
        string nativeJs = Assert.Single(manifest.RootElement.GetProperty("Assets").EnumerateArray()
            .Select(asset => asset.GetProperty("Identity").GetString()!)
            .Where(path => Path.GetFileName(path) == "dotnet.native.js"));
        AssertPrelinkedNativeAssets(buildOutput, Path.GetDirectoryName(nativeJs)!,
            expectDiagnostics: true, expectSymbolMap: !publishWithDiagnostics);

        string publishProperty = requestHotReload ? "-p:MetadataUpdaterSupport=true" : "";
        (_, string publishOutput) = BlazorPublish(info, config, new PublishOptions(AssertAppBundle: false, UseCache: false,
            ExtraMSBuildArgs: $"--no-build {publishProperty} -p:EventSourceSupport={publishWithDiagnostics} -p:WasmEmitSymbolMap={publishWithDiagnostics}"));
        string frameworkDir = GetBuildPaths(config, forPublish: true).BinFrameworkDir;
        Assert.DoesNotContain("Linking browser WASM", publishOutput);
        AssertPrelinkedNativeAssets(buildOutput, frameworkDir, !trim, publishWithDiagnostics);
        Assert.Empty(Directory.GetFiles(Path.Combine(frameworkDir, "..", ".."), "dotnet.diagnostics*"));
        Assert.Empty(Directory.GetFiles(Path.Combine(frameworkDir, "..", ".."), "dotnet.native*.js.symbols"));
        Assert.Equal(publishWithDiagnostics ? 1 : 0, Directory.GetFiles(frameworkDir, "dotnet.diagnostics*.js").Length);

        if (publishWithDiagnostics)
        {
            using JsonDocument publishManifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(objDir, "staticwebassets.publish.json")));
            string[] identities = publishManifest.RootElement.GetProperty("Assets").EnumerateArray()
                .Select(asset => asset.GetProperty("Identity").GetString()!).ToArray();
            string symbolMap = Assert.Single(identities.Where(path => Path.GetFileName(path) == "dotnet.native.js.symbols"));
            string diagnosticsModule = Assert.Single(identities.Where(path => Path.GetFileName(path) == "dotnet.diagnostics.js"));
            Assert.Equal(Path.GetFullPath(Path.Combine(objDir, "wasm", "prelinked", "diagnostics", "dotnet.native.js.symbols")), symbolMap);
            Assert.Equal(Path.GetFullPath(Path.Combine(objDir, "wasm", "publish-native", "dotnet.diagnostics.js")), diagnosticsModule);
        }

        var bootConfig = _provider.GetBootJson(_provider.GetBootConfigPath(frameworkDir));
        var resources = Assert.IsType<AssetsData>(bootConfig.resources);
        Assert.Equal(publishWithDiagnostics, resources.jsModuleDiagnostics?.Count > 0);
        Assert.Equal(publishWithDiagnostics, resources.wasmSymbols?.Count > 0);
        string? publishedDiagnosticPorts = null;
        bootConfig.environmentVariables?.TryGetValue("DOTNET_DiagnosticPorts", out publishedDiagnosticPorts);
        Assert.Equal(publishWithDiagnostics ? diagnosticPorts : null, publishedDiagnosticPorts);

        if (trim)
        {
            string selectionStamp = Path.Combine(objDir, "linked.semaphore.wasm-corelib");
            Assert.EndsWith(Path.Combine("data", "native-flavors", "production", "System.Private.CoreLib.dll"), File.ReadAllText(selectionStamp).Trim());
            (_, string developmentOutput) = BlazorPublish(info, config, new PublishOptions(AssertAppBundle: false, UseCache: false,
                ExtraMSBuildArgs: "--no-build -p:WasmNativeFlavor=Development -p:EventSourceSupport=false"));
            Assert.Contains("Optimizing assemblies for size. This process might take a while.", developmentOutput);
            AssertPrelinkedNativeAssets(buildOutput, frameworkDir, expectDiagnostics: true, expectSymbolMap: false);
        }
    }

    [Theory, TestCategory("no-workload")]
    [InlineData(false, "MetadataUpdaterSupport", "MetadataUpdater")]
    [InlineData(true, "MetadataUpdaterSupport", "MetadataUpdater")]
    [InlineData(true, "EventSourceSupport", "EventSourceSupport=true")]
    [InlineData(true, null, "The Production native prelink requires a trimmed publish.")]
    public void CoreClrPrelinkRejectsUnsupportedProductionFeature(bool publish, string? property, string expectedError)
    {
        const Configuration config = Configuration.Release;
        ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.BlazorBasicTestApp, "coreclr_hotreload_conflict",
            extraProperties: """
                <PublishTrimmed>false</PublishTrimmed>
                <PublishReadyToRun>false</PublishReadyToRun>
                """);
        string args = "-p:WasmNativeFlavor=Production";
        if (property is not null)
        {
            args += $" -p:{property}=true";
            expectedError += " requires the Development native prelink.";
        }
        if (property != "EventSourceSupport")
            args += " -p:EventSourceSupport=false";
        string output;
        if (publish)
        {
            BlazorBuild(info, config, new BuildOptions(AssertAppBundle: false));
            (_, output) = BlazorPublish(info, config, new PublishOptions(AssertAppBundle: false, ExpectSuccess: false,
                UseCache: false, ExtraMSBuildArgs: $"--no-build {args}"));
        }
        else
        {
            (_, output) = BlazorBuild(info, config, new BuildOptions(AssertAppBundle: false, ExpectSuccess: false,
                ExtraMSBuildArgs: args));
        }

        Assert.Contains(expectedError, output);
    }

    [Theory, TestCategory("no-workload")]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void CoreClrPrelinkedTrimmedPublishSelectsFlavorFromMetadataUpdaterSupport(bool metadataUpdaterSupport, bool hostOption)
    {
        const Configuration config = Configuration.Release;
        ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.BlazorBasicTestApp, $"metadata_updater_{metadataUpdaterSupport}_{hostOption}",
            extraProperties: """
                <PublishTrimmed>true</PublishTrimmed>
                <PublishReadyToRun>false</PublishReadyToRun>
                <WasmBuildNative>false</WasmBuildNative>
                <WasmEmitSymbolMap>false</WasmEmitSymbolMap>
                <EventSourceSupport>false</EventSourceSupport>
                """,
            extraItems: """
                <RuntimeHostConfigurationOption Include="System.Reflection.Metadata.MetadataUpdater.IsSupported"
                                                Value="$(TestMetadataUpdaterHostOption)" Trim="true"
                                                Condition="'$(TestMetadataUpdaterHostOption)' != ''" />
                """);

        (_, string buildOutput) = BlazorBuild(info, config, new BuildOptions(AssertAppBundle: false));
        (_, string publishOutput) = BlazorPublish(info, config, new PublishOptions(AssertAppBundle: false,
            UseCache: false,
            ExtraMSBuildArgs: $"--no-build -p:MetadataUpdaterSupport={metadataUpdaterSupport} -p:TestMetadataUpdaterHostOption={hostOption}"));

        Assert.DoesNotContain("Linking browser WASM", publishOutput);
        AssertPrelinkedNativeAssets(buildOutput, GetBuildPaths(config, forPublish: true).BinFrameworkDir,
            expectDiagnostics: metadataUpdaterSupport, expectSymbolMap: false);
    }

    [Theory, TestCategory("no-workload")]
    [InlineData("Development", true)]
    [InlineData("Production", false)]
    public async Task CoreClrPrelinkedMetadataUpdaterFollowsNativeFlavor(string nativeFlavor, bool expectSupported)
    {
        const Configuration config = Configuration.Debug;
        ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.BlazorBasicTestApp, $"coreclr_metadata_updater_{nativeFlavor}",
            extraProperties: $"""
                <EventSourceSupport>false</EventSourceSupport>
                <PublishReadyToRun>false</PublishReadyToRun>
                """,
            extraItems: """<WasmEnvironmentVariable Include="DOTNET_MODIFIABLE_ASSEMBLIES" Value="debug" />""");
        File.Copy(Path.Combine(BuildEnvironment.TestAssetsPath, "BlazorProbes", "MetadataUpdaterProbe.cs"),
            Path.Combine(_projectDir, "MetadataUpdaterProbe.cs"));
        UpdateFile(Path.Combine("Pages", "Counter.razor"), new Dictionary<string, string>
        {
            ["currentCount++;"] = "currentCount++;\n        MetadataUpdaterProbe.Run();"
        });

        (_, string buildOutput) = BlazorBuild(info, config, new BuildOptions(AssertAppBundle: false));
        Assert.DoesNotContain("Linking browser WASM", buildOutput);

        (_, string publishOutput) = BlazorPublish(info, config, new PublishOptions(AssertAppBundle: false,
            UseCache: false,
            ExtraMSBuildArgs: $"--no-build -p:PublishTrimmed={!expectSupported} -p:WasmBuildNative=false -p:WasmNativeFlavor={nativeFlavor}"));
        AssertPrelinkedNativeAssets(buildOutput, GetBuildPaths(config, forPublish: true).BinFrameworkDir,
            expectDiagnostics: expectSupported, expectSymbolMap: false);
        Assert.DoesNotContain("Linking browser WASM", publishOutput);
        RunResult result = await RunForPublishWithWebServer(new BlazorRunOptions(config));
        Assert.Contains(result.TestOutput, m => m.Contains($"MetadataUpdater.IsSupported: {expectSupported}"));
        if (!expectSupported)
        {
            Assert.Contains(result.TestOutput, m => m.Contains("MetadataUpdater.ApplyUpdate: System.PlatformNotSupportedException"));
        }
    }

    private static RuntimePackAssets AssertPrelinkedNativeAssets(string output, string frameworkDir, bool expectDiagnostics, bool expectSymbolMap)
    {
        Assert.DoesNotContain("Linking browser WASM", output);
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

        return runtimePack;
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
        File.Copy(Path.Combine(BuildEnvironment.TestAssetsPath, "BlazorProbes", "InvariantCultureProbe.cs"),
            Path.Combine(_projectDir, "InvariantCultureProbe.cs"));
        string counterPath = Path.Combine("Pages", "Counter.razor");
        UpdateFile(counterPath, new Dictionary<string, string>
        {
            ["currentCount++;"] = "currentCount++;\n        InvariantCultureProbe.Run();"
        });
        string allText = File.ReadAllText(Path.Combine(_projectDir, counterPath));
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

    [Theory, TestCategory("no-workload")]
    [InlineData(null, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task ActivitySourceFeatureSwitch(bool? support, bool expected)
    {
        const Configuration config = Configuration.Release;
        const string properties = """
            <PublishReadyToRun>false</PublishReadyToRun>
            <PublishTrimmed>true</PublishTrimmed>
            """;
        string extraItems = support is bool enabled
            ? $"""<RuntimeHostConfigurationOption Include="System.Diagnostics.ActivitySource.IsSupported" Value="{enabled.ToString().ToLowerInvariant()}" Trim="true" />"""
            : "";
        ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.BlazorBasicTestApp,
            $"activitysource_{support}", extraProperties: properties, extraItems: extraItems);

        UpdateFile(Path.Combine("Pages", "Counter.razor"), new Dictionary<string, string>
        {
            ["""<p role="status">Current count: @currentCount</p>"""] = """
                <p role="status">Current count: @currentCount</p>
                <p id="activity-source-sampled">@activitySampled</p>
                """,
            ["private int currentCount = 0;"] = """
                private int currentCount = 0;
                private bool activitySampled;
                """,
            ["currentCount++;"] = """
                currentCount++;
                using var source = new System.Diagnostics.ActivitySource("wbt-probe");
                using var listener = new System.Diagnostics.ActivityListener
                {
                    ShouldListenTo = static candidate => candidate.Name == "wbt-probe",
                    Sample = static (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) =>
                        System.Diagnostics.ActivitySamplingResult.AllData,
                };
                System.Diagnostics.ActivitySource.AddActivityListener(listener);
                using var activity = source.StartActivity("counter");
                activitySampled = activity is not null;
                """
        });

        BlazorRunOptions runOptions = new(config, Test: async page =>
            Assert.Equal(expected.ToString(), await page.Locator("#activity-source-sampled").InnerTextAsync()));
        if (support is null)
        {
            BuildProject(info, config, new BuildOptions());
            await RunForBuildWithDotnetRun(runOptions);
        }
        else
        {
            PublishProject(info, config, new PublishOptions());
            await RunForPublishWithWebServer(runOptions);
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
}
