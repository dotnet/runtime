// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.NET.Sdk.WebAssembly;
using Microsoft.NET.WebAssembly.Webcil;
using Microsoft.Playwright;
using Xunit;

#nullable enable

namespace Wasm.Build.Tests.Blazor;

public partial class EventPipeDiagnosticsTests
{
    private const string DiagnosticsProjectReference = """<ProjectReference Include="../DiagnosticsScenarios/DiagnosticsScenarios.csproj" />""";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [TestCategory("no-workload")]
    public async Task BlazorReadyToRunPgoRoundtrip(bool composite)
    {
        Configuration config = Configuration.Release;
        bool cpuSampling = !composite;
        // Optimize crossgen2, not Csc: both publishes must retain the same configuration-specific IL.
        ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.BlazorBasicTestApp, "blazor_basic_block_pgo",
            extraProperties: $"""
                <EnableDiagnostics>true</EnableDiagnostics>
                <WasmDebugLevel>0</WasmDebugLevel>
                <WasmEnableThreads>false</WasmEnableThreads>
                <PublishReadyToRun>true</PublishReadyToRun>
                <PublishReadyToRunComposite>{composite.ToString().ToLowerInvariant()}</PublishReadyToRunComposite>
                <PublishTrimmed>false</PublishTrimmed>
                <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
                <PublishReadyToRunPgoInstrumentation Condition="'$(WasmBuildTestConsumePgo)' != 'true'">true</PublishReadyToRunPgoInstrumentation>
                <PublishReadyToRunPgoInstrumentation Condition="'$(WasmBuildTestConsumePgo)' == 'true'">false</PublishReadyToRunPgoInstrumentation>
                <WasmPerformanceInstrumentation>{(cpuSampling ? "all" : "")}</WasmPerformanceInstrumentation>
                <_WasmBuildTestCompilerLogPath>$([System.IO.Path]::Combine('$(MSBuildProjectDirectory)', '$(WasmBuildTestCompilerLog)'))</_WasmBuildTestCompilerLogPath>
                <PublishReadyToRunCrossgen2ExtraArgs>$(PublishReadyToRunCrossgen2ExtraArgs);--optimize;--parallelism:1;--codegenopt:JitDisasm=*WasmPgoScenarios:*;--codegenopt:JitStdOutFile=&quot;$(_WasmBuildTestCompilerLogPath)&quot;</PublishReadyToRunCrossgen2ExtraArgs>
                """,
            extraItems: DiagnosticsProjectReference + """
                <PublishReadyToRunPgoFiles Include="$(WasmBuildTestReadyToRunProfile)" Condition="'$(WasmBuildTestReadyToRunProfile)' != ''" />
                <WasmEnvironmentVariable Include="DOTNET_EventPipeThreadSamplingRate" Value="2147483647" />
                <Compile Remove="FallbackLibrary\**\*.cs" />
                <ProjectReference Include="FallbackLibrary\FallbackLibrary.csproj" />
                <PublishReadyToRunExclude Include="FallbackLibrary.dll" Condition="'$(WasmBuildTestConsumePgo)' != 'true' and '$(PublishReadyToRunComposite)' != 'true'" />
                """);

        ReplaceFile(Path.Combine("Pages", "Counter.razor"),
            Path.Combine(_projectDir, "..", "DiagnosticsScenarios", "PgoCounter.razor"));
        ReplaceFile("CounterCpuSampling.cs", Path.Combine(BuildEnvironment.TestAssetsPath, "BlazorProbes", "CounterCpuSampling.cs"));
        AddCpuSamplingScenarios();
        string fallbackDirectory = Path.Combine(_projectDir, "FallbackLibrary");
        Directory.CreateDirectory(fallbackDirectory);
        File.WriteAllText(Path.Combine(fallbackDirectory, "FallbackLibrary.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>{DefaultTargetFrameworkForBlazor}</TargetFramework>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(fallbackDirectory, "Fallback.cs"), """
            // Licensed to the .NET Foundation under one or more agreements.
            // The .NET Foundation licenses this file to you under the MIT license.

            using System.Runtime.CompilerServices;

            namespace FallbackLibrary;

            public static class WasmPgoScenarios
            {
                [MethodImpl(MethodImplOptions.NoInlining)]
                public static int InterpOnly(int value) => value * 7;
            }
            """);
        File.AppendAllText(Path.Combine(_projectDir, "Pages", "Counter.razor"), """

            @code {
                protected override void OnInitialized()
                {
                    if (FallbackLibrary.WasmPgoScenarios.InterpOnly(6) != 42)
                        throw new System.Exception("Fallback method returned an unexpected result");
                }
            }
            """);
        string buildArgs = GetPgoBuildArgs(config);
        (_, string buildOutput) = BlazorPublish(info, config, new PublishOptions(
            UseCache: false, AssertAppBundle: false,
            ExtraMSBuildArgs: $"{buildArgs} -p:WasmBuildTestCompilerLog=pgo-instrumented.jit.txt"));
        SaveCompilerLog(info, "pgo-instrumented.jit.txt");
        string frameworkDir = GetBlazorBinFrameworkDir(config, forPublish: true);
        AssetsData producerAssets = (AssetsData)_provider.GetBootJson(_provider.GetBootConfigPath(frameworkDir)).resources;
        WebcilAsset? producerAsset = GetPublishedModuleAssets(producerAssets).FirstOrDefault();
        Assert.True(producerAsset is not null, $"No boot-listed managed modules in {frameworkDir}.");
        string unlistedArtifact = Path.Combine(frameworkDir, "unlisted-compiler-artifact.wasm");
        File.Copy(Path.Combine(frameworkDir, producerAsset.name), unlistedArtifact);
        Dictionary<string, Guid> producerMvids;
        try
        {
            producerMvids = GetPublishedModuleMvids(config);
        }
        finally
        {
            File.Delete(unlistedArtifact);
        }

        AssertCompilerInlines("pgo-instrumented.jit.txt", "DirectCalls", 2);
        AssertCompilerInlines("pgo-instrumented.jit.txt", "GenericCalls", 3);
        AssertCompilerInlines("pgo-instrumented.jit.txt", "FoldedCalls", 1);
        foreach (string method in new[] { "ProfiledCast", "ProfiledInterface", "ProfiledVirtual" })
            Assert.Contains("CORINFO_HELP_CLASSPROFILE64", GetCompilerMethodListing("pgo-instrumented.jit.txt", method));
        Assert.Contains("CORINFO_HELP_DELEGATEPROFILE64", GetCompilerMethodListing("pgo-instrumented.jit.txt", "ProfiledDelegate"));

        string tracePath = Path.Combine(info.LogPath, "basic-block.nettrace");
        await RunForPublishWithWebServer(new BlazorRunOptions(config, CheckCounter: false, TimeoutSeconds: 60,
            Test: async page =>
            {
                Assert.Equal("", await page.EvaluateAsync<string>(
                    "globalThis.getDotnetRuntime(0).getConfig().environmentVariables.DOTNET_InterpPGO ?? ''"));
                Assert.Equal(cpuSampling ? "*" : "", await page.EvaluateAsync<string>(
                    "globalThis.getDotnetRuntime(0).getConfig().environmentVariables.DOTNET_WasmPerformanceInstrumentation ?? ''"));
                await SetupCounterPage(page, "basic-block.nettrace", "collectPgoTrace", uploadTrace: false);
                await ClickAndCollect(page, tracePath);
                Assert.Equal("Iterations: 5", await page.Locator("#iterations").InnerTextAsync());
                Assert.Equal("Current count: 159", await page.Locator("p[role='status']").InnerHTMLAsync());
                if (cpuSampling)
                {
                    // Start sampling with a fresh Counter instance after the training trace has finished.
                    await page.GetByRole(AriaRole.Link, new() { Name = "Home", Exact = true }).ClickAsync();
                    await SetupCounterPage(page, "pgo-producer-cpu.nettrace", "collectCpuSamples", uploadTrace: false);
                    await ClickAndCollect(page, Path.Combine(info.LogPath, "pgo-producer-cpu.nettrace"));
                }
            }));

        (string mibcPath, string ordinaryMibcPath) = CreatePgoProfile(info, config, buildOutput, tracePath, producerMvids,
            interpretedFallback: !composite);
        if (cpuSampling)
            AssertReadyToRunCpuSamples(info, "pgo-producer-cpu.nettrace");

        // Fingerprinted producer assets must not mask an incremental consumer publish.
        Directory.Delete(GetBlazorBinFrameworkDir(config, forPublish: true), recursive: true);
        if (!composite)
        {
            PublishConsumer(ordinaryMibcPath, "ordinary", "pgo-ordinary.jit.txt");
            Assert.False(FindCompilerMethodListing("pgo-ordinary.jit.txt", "InterpOnly").Success,
                "The interpreted method was precompiled without its interpreted-rundown profile entry.");
        }

        PublishConsumer(mibcPath, "basic-block", "pgo-consumed.jit.txt");
        Dictionary<string, Guid> consumerMvids = GetPublishedModuleMvids(config);
        Assert.Equal(
            producerMvids.OrderBy(module => module.Key, StringComparer.Ordinal).ToArray(),
            consumerMvids.OrderBy(module => module.Key, StringComparer.Ordinal).ToArray());
        AssertMeasuredPgoCount("Helper", 15);
        AssertMeasuredPgoCount("EntryAndBackedge", 2);
        AssertMeasuredPgoCount("IlZeroBackedge", 1);
        AssertMeasuredPgoCount("SwitchEdges", 10);
        AssertMeasuredPgoCount("ExceptionEdges", 2);
        AssertCompilerInlines("pgo-consumed.jit.txt", "GenericCalls", 3, withPgo: 3);
        AssertCompilerInlines("pgo-consumed.jit.txt", "DirectCalls", 2, withPgo: 2);
        AssertCompilerInlines("pgo-consumed.jit.txt", "FoldedCalls", 1, withPgo: 1);
        AssertConsumedTypeProfiles("pgo-consumed.jit.txt");
        Assert.Contains("; ReadyToRun compilation", GetCompilerMethodListing("pgo-consumed.jit.txt", "InterpOnly"));
        await RunForPublishWithWebServer(new BlazorRunOptions(config, CheckCounter: false, TimeoutSeconds: 60,
            Test: async page =>
            {
                if (cpuSampling)
                {
                    await SetupCounterPage(page, "pgo-cpu.nettrace", "collectCpuSamples", uploadTrace: false);
                    await ClickAndCollect(page, Path.Combine(info.LogPath, "pgo-cpu.nettrace"), clickCount: 6);
                }
                else
                {
                    await page.Locator("text=Counter").ClickAsync();
                    for (int i = 0; i < 6; i++)
                        await page.Locator("text=\"Click me\"").ClickAsync();
                }
                Assert.Equal("Iterations: 6", await page.Locator("#iterations").InnerTextAsync());
                Assert.Equal("Current count: 159", await page.Locator("p[role='status']").InnerHTMLAsync());
                await page.EvaluateAsync("console.log('WASM EXIT 0')");
            }));
        if (cpuSampling)
            AssertReadyToRunCpuSamples(info, "pgo-cpu.nettrace");

        void PublishConsumer(string profile, string label, string compilerLog)
        {
            BlazorPublish(info, config, new PublishOptions(
                UseCache: false, AssertAppBundle: false, Label: $"consume-{label}",
                ExtraMSBuildArgs: $"{buildArgs} -p:WasmBuildTestConsumePgo=true -p:WasmBuildTestCompilerLog={compilerLog} -p:WasmBuildTestReadyToRunProfile=\"{profile}\""));
            SaveCompilerLog(info, compilerLog);
        }
    }

    private void AssertReadyToRunCpuSamples(ProjectInfo info, string traceFile)
    {
        using var source = TraceLog.OpenOrConvert(ConvertTrace(info, traceFile));
        foreach (string method in new[] { "Pages.Counter.CpuSamplingTarget", "CpuSamplingScenarios.ReversePInvokeTarget" })
            Assert.Contains(source.CallStacks, stack =>
                stack.CodeAddress.FullMethodName.StartsWith($"BlazorBasicTestApp.{method}(", StringComparison.Ordinal) &&
                (stack.CodeAddress.Address & 0x80000000UL) != 0);
    }
    private static void AssertTypeHistograms(JsonElement[] methods)
    {
        AssertHistogram("ProfiledCast", "HandleHistogramTypes", "CastHot", "CastCold");
        AssertHistogram("ProfiledInterface", "HandleHistogramTypes", "ReceiverHot", "ReceiverCold");
        AssertHistogram("ProfiledVirtual", "HandleHistogramTypes", "ReceiverHot", "ReceiverCold");
        AssertHistogram("ProfiledDelegate", "HandleHistogramMethods", ".DelegateHot(", ".DelegateCold(");

        void AssertHistogram(string name, string tableKind, string hot, string cold)
        {
            JsonElement[] schema = Assert.Single(methods, method => method.GetProperty("Method").GetString()!.Contains($".{name}(", StringComparison.Ordinal))
                .GetProperty("InstrumentationData").EnumerateArray().ToArray();
            JsonElement count = Assert.Single(schema, record => record.GetProperty("InstrumentationKind").GetString() == "HandleHistogramLongCount");
            JsonElement table = Assert.Single(schema, record => record.GetProperty("InstrumentationKind").GetString() == tableKind);
            Assert.Equal(5, count.GetProperty("Data").GetInt64());
            Assert.Equal(count.GetProperty("ILOffset").GetInt32(), table.GetProperty("ILOffset").GetInt32());
            string[] samples = GetHistogramSamples(table);
            Assert.Equal(5, samples.Length);
            Assert.Equal(4, samples.Count(value => value.Contains(hot, StringComparison.Ordinal)));
            Assert.Single(samples, value => value.Contains(cold, StringComparison.Ordinal));
        }

    }

    private void AssertConsumedTypeProfiles(string compilerLog)
    {
        string listing = GetCompilerMethodListing(compilerLog, "ProfiledCast");
        Assert.Contains("; ReadyToRun compilation", listing);
        Assert.DoesNotContain("CORINFO_HELP_CLASSPROFILE64", listing);
        Assert.Matches(@"(?m)^\s+i32\.eq\s*$", listing);
        Assert.Contains("CORINFO_HELP_ISINSTANCEOFANY", listing);
        foreach (string name in new[] { "ProfiledInterface", "ProfiledVirtual" })
        {
            string dispatch = GetCompilerMethodListing(compilerLog, name);
            Assert.Contains("; ReadyToRun compilation", dispatch);
            Assert.DoesNotContain("CORINFO_HELP_CLASSPROFILE64", dispatch);
            Assert.Matches(@"(?m)^\s+i32\.(eq|ne)\s*$", dispatch);
            Assert.Matches(@"\b(?:deferred\.call|call(?:_indirect)?)\b[^\r\n]*ReceiverHot:Run", dispatch);
            Assert.Contains(name == "ProfiledInterface" ? "CORINFO_HELP_VIRTUAL_FUNC_PTR" : "+Receiver:Run", dispatch);
        }
        string delegateDispatch = GetCompilerMethodListing(compilerLog, "ProfiledDelegate");
        Assert.Contains("; ReadyToRun compilation", delegateDispatch);
        Assert.DoesNotContain("CORINFO_HELP_DELEGATEPROFILE64", delegateDispatch);
        Assert.Matches(@"(?m)^\s+i32\.(eq|ne)\s*$", delegateDispatch);
        Assert.Matches(@"(?m)\bi32\.const 731[ \t]*\r?$", delegateDispatch);
        Assert.Contains("call_indirect", delegateDispatch);
    }

    private string GetPgoBuildArgs(Configuration appConfiguration)
    {
        Configuration compilerConfiguration = appConfiguration;
        if (EnvironmentVariables.BuiltNuGetsPath is string packagesPath)
        {
            string? configurationName = new DirectoryInfo(packagesPath).Parent?.Name;
            if (Enum.TryParse(configurationName, out Configuration packageConfiguration) &&
                packageConfiguration is Configuration.Debug or Configuration.Release)
                compilerConfiguration = packageConfiguration;
        }

        string compilerArgs = GetR2RBuildArgs(compilerConfiguration);
        // Helix deploys compiler NuGets; only local runs can use an in-build compiler.
        if (!EnvironmentVariables.IsRunningOnCI)
            Assert.Contains("-p:Crossgen2InBuildDir=", compilerArgs);
        _testOutput.WriteLine($"PGO compiler configuration: {compilerConfiguration}; " +
            (string.IsNullOrEmpty(compilerArgs) ? "SDK-resolved crossgen2 package" : compilerArgs));

        return $"{compilerArgs} -p:UsingBrowserRuntimeWorkload=false";
    }

    private void SaveCompilerLog(ProjectInfo info, string fileName)
    {
        string path = Path.Combine(_projectDir, fileName);
        Assert.True(File.Exists(path),
            $"Crossgen2 did not emit {path}; expected JitDisasm=*WasmPgoScenarios:* to match the test methods.");
        File.Copy(path, Path.Combine(info.LogPath, fileName));
    }

    private string GetCompilerMethodListing(string fileName, string method)
    {
        Match listing = FindCompilerMethodListing(fileName, method);
        Assert.True(listing.Success, $"Missing R2R compiler listing for WasmPgoScenarios:{method} in {fileName}");

        return listing.Groups["body"].Value;
    }

    private Match FindCompilerMethodListing(string fileName, string method)
    {
        string path = Path.Combine(_projectDir, fileName);
        Assert.True(File.Exists(path), $"Missing compiler evidence: {path}");

        return Regex.Match(File.ReadAllText(path),
            $@"(?ms)^; Assembly listing for method [^\r\n]*WasmPgoScenarios:{Regex.Escape(method)}\([^\r\n]*\r?\n(?<body>.*?)(?=^; Assembly listing for method |\z)");
    }

    private void AssertMeasuredPgoCount(string method, long count)
    {
        string listing = GetCompilerMethodListing("pgo-consumed.jit.txt", method);
        Assert.Contains("; ReadyToRun compilation", listing);
        // Normal optimization can reclassify an incorporated edge profile as synthesized.
        Match hotness = Regex.Match(listing, @"; with (?:Static|Synthesized) PGO: fgCalledCount is ([0-9]+(?:\.[0-9]+)?)");
        Assert.True(hotness.Success, $"No PGO entry count for {method}:{Environment.NewLine}{listing}");
        Assert.Equal((double)count, double.Parse(hotness.Groups[1].Value, CultureInfo.InvariantCulture));
    }

    private void AssertCompilerInlines(string fileName, string method, int total, int? withPgo = null)
    {
        string listing = GetCompilerMethodListing(fileName, method);
        Assert.Contains("; ReadyToRun compilation", listing);
        Match inlines = Regex.Match(listing,
            @"; (\d+) inlinees with PGO data; (\d+) single block inlinees; (\d+) inlinees without PGO data");
        Assert.True(inlines.Success, $"Missing inline evidence for {method}:{Environment.NewLine}{listing}");
        Assert.Equal(total, Enumerable.Range(1, 3).Sum(i => int.Parse(inlines.Groups[i].Value, CultureInfo.InvariantCulture)));
        if (withPgo is int expected)
            Assert.Equal(expected, int.Parse(inlines.Groups[1].Value, CultureInfo.InvariantCulture));
    }

    private Dictionary<string, Guid> GetPublishedModuleMvids(Configuration config)
    {
        var modules = new Dictionary<string, Guid>(StringComparer.Ordinal);
        string frameworkDir = GetBlazorBinFrameworkDir(config, forPublish: true);
        AssetsData assets = (AssetsData)_provider.GetBootJson(_provider.GetBootConfigPath(frameworkDir)).resources;
        foreach (WebcilAsset asset in GetPublishedModuleAssets(assets))
        {
            string path = Path.Combine(frameworkDir, asset.name);
            if (asset.isBundle == true)
            {
                var bundle = new WebcilBundleReader(path);
                foreach ((string fileName, Guid mvid) in bundle.AssemblyMvids)
                {
                    modules.Add(Path.GetFileNameWithoutExtension(fileName), mvid);
                }
                continue;
            }

            using var stream = File.OpenRead(path);
            using var reader = new WebcilReader(stream);
            MetadataReader metadata = reader.GetMetadataReader();
            modules.Add(metadata.GetString(metadata.GetAssemblyDefinition().Name),
                metadata.GetGuid(metadata.GetModuleDefinition().Mvid));
        }

        return modules;
    }

    private static IEnumerable<WebcilAsset> GetPublishedModuleAssets(AssetsData assets)
        // Composite owners and unlisted compiler artifacts are not original IL assemblies.
        => assets.coreAssembly.Concat(assets.assembly).Where(asset => asset.isCompositeImage != true);

    private string CopyPgoReferences(ProjectInfo info, Configuration config, string buildOutput,
        IReadOnlyDictionary<string, Guid> publishedMvids, string directoryName)
    {
        string? runtimePack = ProjectProviderBase.TryGetRuntimePackDirFromBuildOutput(buildOutput);
        Assert.NotNull(runtimePack);
        string referenceDir = Path.Combine(info.LogPath, directoryName);
        Directory.CreateDirectory(referenceDir);

        // The SDK's app TFM and the local runtime pack TFM may differ. Resolve references by the
        // MVIDs from boot-listed assets, not by the TFM or an arbitrary bin directory.
        var candidates = new Dictionary<Guid, string>();
        foreach (string directory in new[] {
            Path.Combine(_projectDir, "bin", config.ToString()),
            Path.Combine(runtimePack!, "runtimes", "browser-wasm", "lib") })
        {
            foreach (string path in Directory.EnumerateFiles(directory, "*.dll", SearchOption.AllDirectories))
            {
                using var stream = File.OpenRead(path);
                if (stream.ReadByte() != 'M' || stream.ReadByte() != 'Z')
                    continue;
                stream.Position = 0;
                using var reader = new PEReader(stream);
                if (!reader.HasMetadata)
                    continue;
                MetadataReader metadata = reader.GetMetadataReader();
                candidates.TryAdd(metadata.GetGuid(metadata.GetModuleDefinition().Mvid), path);
            }
        }

        foreach ((string name, Guid mvid) in publishedMvids)
        {
            Assert.True(candidates.TryGetValue(mvid, out string? reference),
                $"No matching IL reference for published {name}, MVID {mvid}");
            File.Copy(reference!, Path.Combine(referenceDir, name + ".dll"), overwrite: true);
        }
        Assert.True(File.Exists(Path.Combine(referenceDir, "System.Private.CoreLib.dll")));
        Assert.True(File.Exists(Path.Combine(referenceDir, "BlazorBasicTestApp.dll")));
        Assert.True(File.Exists(Path.Combine(referenceDir, "DiagnosticsScenarios.dll")));

        return referenceDir;
    }

    private (string MibcPath, JsonElement[] Methods) CreateMibc(ProjectInfo info, string tracePath, string referenceDir,
        string name, string extraArgs = "")
    {
        Assert.True(File.Exists(tracePath), $"Missing trace: {tracePath}");
        string mibcPath = Path.Combine(info.LogPath, name + ".mibc");
        string dumpPath = Path.Combine(info.LogPath, name + ".json");
        RunCreateMibc(tracePath, referenceDir, mibcPath, extraArgs).EnsureSuccessful();
        RunPgoTool($"dump --input \"{mibcPath}\" --output \"{dumpPath}\"").EnsureSuccessful();

        using JsonDocument dump = JsonDocument.Parse(File.ReadAllText(dumpPath));
        return (mibcPath, dump.RootElement.GetProperty("Methods").EnumerateArray().Select(method => method.Clone()).ToArray());
    }

    private CommandResult RunCreateMibc(string tracePath, string referenceDir, string mibcPath, string extraArgs) =>
        RunPgoTool($"create-mibc {extraArgs} --trace \"{tracePath}\" --reference \"{Path.Combine(referenceDir, "*.dll")}\" --output \"{mibcPath}\"");

    private CommandResult RunPgoTool(string args)
    {
        // dotnet-pgo is deployed next to the test by the _AddDotnetPgoToTestPayload target.
        string tool = Path.Combine(AppContext.BaseDirectory, "dotnet-pgo", "dotnet-pgo.dll");
        Assert.True(File.Exists(tool), $"Missing dotnet-pgo payload: {tool}");
        using var command = new DotNetCommand(s_buildEnv, _testOutput, useDefaultArgs: false).WithWorkingDirectory(_projectDir);
        return command.ExecuteWithCapturedOutput($"exec \"{tool}\" {args}");
    }

    // Histogram tables have a fixed number of slots; unfilled slots are dumped as zero or unknown entries.
    private static string[] GetHistogramSamples(JsonElement table)
        => table.GetProperty("Data").EnumerateArray().Select(sample => sample.GetString()!)
            .Where(sample => sample is not ("0" or "null") && !sample.StartsWith("UnknownType(", StringComparison.Ordinal))
            .ToArray();

    private (string Profile, string OrdinaryProfile) CreatePgoProfile(ProjectInfo info, Configuration config, string buildOutput, string tracePath,
        IReadOnlyDictionary<string, Guid> publishedMvids, bool interpretedFallback)
    {
        Assert.True(File.Exists(tracePath), $"Missing trace: {tracePath}");
        string referenceDir = CopyPgoReferences(info, config, buildOutput, publishedMvids, "basic-block-references");
        if (config == Configuration.Release)
        {
            using var stream = File.OpenRead(Path.Combine(referenceDir, "DiagnosticsScenarios.dll"));
            using var reader = new PEReader(stream);
            MetadataReader metadata = reader.GetMetadataReader();
            MethodDefinitionHandle handle = Assert.Single(metadata.MethodDefinitions,
                methodHandle => metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "IlZeroBackedge");
            byte[]? il = reader.GetMethodBody(metadata.GetMethodDefinition(handle).RelativeVirtualAddress).GetILBytes();
            Assert.NotNull(il);
            Assert.Equal((byte)OpCodes.Ldsfld.Value, il[0]);
            Assert.Equal((byte)OpCodes.Ret.Value, il[^1]);
            Assert.Equal((byte)OpCodes.Bgt_S.Value, il[^3]);
            Assert.Equal(0, il.Length - 1 + (sbyte)il[^2]);
        }

        (string ordinaryMibcPath, JsonElement[] ordinaryMethods) = CreateMibc(info, tracePath, referenceDir, "ordinary");
        int ordinaryEventCount = GetConvertedEventCount();
        string cachedMibcPath = Path.Combine(info.LogPath, "cached-rundown.mibc");
        CommandResult cachedResult = RunCreateMibc(Path.ChangeExtension(tracePath, ".etlx"), referenceDir,
            cachedMibcPath, "--include-interpreted-rundown").EnsureFailed();
        Assert.Contains("requires the original .nettrace", cachedResult.Output);
        Assert.False(File.Exists(cachedMibcPath));

        if (interpretedFallback)
            Assert.DoesNotContain(ordinaryMethods, method =>
                method.GetProperty("Method").GetString()!.Contains("FallbackLibrary.WasmPgoScenarios.InterpOnly(", StringComparison.Ordinal));
        (string mibcPath, JsonElement[] allMethods) = CreateMibc(info, tracePath, referenceDir, "basic-block", "--include-interpreted-rundown");
        int rundownEventCount = GetConvertedEventCount();
        Assert.True(rundownEventCount > ordinaryEventCount,
            $"Expected the opt-in conversion to retain more events: ordinary={ordinaryEventCount}, opt-in={rundownEventCount}.");
        AssertTypeHistograms(allMethods);
        JsonElement[] methods = allMethods
            .Where(method => method.GetProperty("Method").GetString()!.Contains("BlazorBasicTestApp.WasmPgoScenarios.", StringComparison.Ordinal))
            .ToArray();
        JsonElement ordinaryHelper = Assert.Single(ordinaryMethods, method => IsMethod(method, "Helper") &&
            method.GetProperty("Method").GetString()!.Contains("BlazorBasicTestApp.WasmPgoScenarios.", StringComparison.Ordinal));
        Assert.Equal(ordinaryHelper.GetProperty("InstrumentationData").GetRawText(),
            Assert.Single(methods, method => IsMethod(method, "Helper")).GetProperty("InstrumentationData").GetRawText());
        AssertEdgeCounts(Assert.Single(methods, method => IsMethod(method, "Helper")), 15);
        AssertEdgeCounts(Assert.Single(methods, method => IsMethod(method, "NestedInlinee")), 15);
        AssertEdgeCounts(Assert.Single(methods, method => IsMethod(method, "DirectCalls")), 1, loopIterations: 10);
        AssertEdgeCounts(Assert.Single(methods, method => IsMethod(method, "GenericCalls")), 1);
        AssertEdgeCounts(Assert.Single(methods, method => IsMethod(method, "FoldedCalls")), 1);
        AssertEdgeCounts(Assert.Single(methods, method => IsMethod(method, "ConstantInlinee")), 1);
        AssertEdgeCounts(Assert.Single(methods, method => IsMethod(method, "EntryAndBackedge")), 2, loopIterations: 7);
        AssertEdgeCounts(Assert.Single(methods, method => IsMethod(method, "IlZeroBackedge")), 1,
            ilZeroBackedge: config == Configuration.Release);
        AssertEdgeCounts(Assert.Single(methods, method => IsMethod(method, "SwitchEdges")), 10);
        AssertEdgeCounts(Assert.Single(methods, method => IsMethod(method, "ExceptionEdges")), 2);
        JsonElement comparison = Assert.Single(allMethods, method => method.GetProperty("Method").GetString()!
            .Contains("System.MemoryExtensions.SequenceEqual<int8>(", StringComparison.Ordinal));
        JsonElement[] comparisonRecords = comparison.GetProperty("InstrumentationData").EnumerateArray().ToArray();
        JsonElement sampleCount = Assert.Single(comparisonRecords,
            record => record.GetProperty("InstrumentationKind").GetString() == "ValueHistogramLongCount");
        JsonElement samples = Assert.Single(comparisonRecords,
            record => record.GetProperty("InstrumentationKind").GetString() == "ValueHistogram");
        Assert.Equal(sampleCount.GetProperty("ILOffset").GetInt32(), samples.GetProperty("ILOffset").GetInt32());
        Assert.Equal(5L, sampleCount.GetProperty("Data").GetInt64());
        Assert.Equal(new[] { "4", "4", "4", "8", "8" }, GetHistogramSamples(samples).Order(StringComparer.Ordinal));
        AssertEdgeCounts(Assert.Single(methods, method => IsMethod(method, "CompareBytes")), 5);
        JsonElement fallback = Assert.Single(allMethods, method =>
            method.GetProperty("Method").GetString()!.Contains("FallbackLibrary.WasmPgoScenarios.InterpOnly(", StringComparison.Ordinal));
        if (interpretedFallback)
            Assert.False(fallback.TryGetProperty("InstrumentationData", out _), fallback.ToString());
        else
            AssertEdgeCounts(fallback, 1);
        Assert.False(fallback.TryGetProperty("ExclusiveWeight", out _), fallback.ToString());
        Assert.DoesNotContain(methods, method => IsMethod(method, "NeverCalled"));
        JsonElement[] generics = methods.Where(method => IsMethod(method, "GenericEntries")).ToArray();
        Assert.Equal(2, generics.Length);
        AssertEdgeCounts(Assert.Single(generics, method => method.GetProperty("Method").GetString()!.Contains("__Canon", StringComparison.Ordinal)), 7);
        AssertEdgeCounts(Assert.Single(generics, method => method.GetProperty("Method").GetString()!.Contains("<int32>", StringComparison.Ordinal)), 6);
        JsonElement deferredFill = Assert.Single(allMethods, method => method.GetProperty("Method").GetString()!.Contains(
            "BlazorBasicTestApp.IntrinsicPgoCalls.DeferredFillCalls(", StringComparison.Ordinal) &&
            method.TryGetProperty("InstrumentationData", out _));
        AssertEdgeCounts(deferredFill, 1);

        return (mibcPath, ordinaryMibcPath);

        int GetConvertedEventCount()
        {
            using var log = new TraceLog(Path.ChangeExtension(tracePath, ".etlx"));
            return log.EventCount;
        }

        static bool IsMethod(JsonElement method, string name)
            => Regex.IsMatch(method.GetProperty("Method").GetString()!, $@"\.{Regex.Escape(name)}(?:<|\()");

        static JsonElement[] GetCounters(JsonElement method)
        {
            Assert.False(method.TryGetProperty("ExclusiveWeight", out _), $"Counts must not become CPU sample weights: {method}");

            return method.GetProperty("InstrumentationData").EnumerateArray()
                .Where(element => element.GetProperty("InstrumentationKind").GetString() is not
                    ("Version" or "NumRuns" or "ValueHistogramLongCount" or "ValueHistogram")).ToArray();
        }

        static void AssertEdgeCounts(JsonElement method, long entries, long? loopIterations = null, bool ilZeroBackedge = false)
        {
            JsonElement[] counters = GetCounters(method);
            Assert.NotEmpty(counters);
            Assert.All(counters, counter => Assert.Equal("EdgeLongCount", counter.GetProperty("InstrumentationKind").GetString()));
            Assert.Equal(entries, counters.Where(counter =>
                counter.GetProperty("Other").GetInt32() == 0 &&
                (!ilZeroBackedge || counter.GetProperty("ILOffset").GetInt32() != 0))
                .Sum(counter => counter.GetProperty("Data").GetInt64()));
            if (ilZeroBackedge)
                Assert.Equal(6, Assert.Single(counters, counter => counter.GetProperty("ILOffset").GetInt32() == 0 &&
                    counter.GetProperty("Other").GetInt32() == 0).GetProperty("Data").GetInt64());
            if (loopIterations is long iterations)
            {
                Assert.True(counters.Length > 1, $"Expected loop and return edge counters: {method}");
                Assert.Contains(counters, counter => counter.GetProperty("Data").GetInt64() == iterations);
            }
        }
    }

    private void ValidateInterpPgoTrace(ProjectInfo info, Configuration config, string traceFileName,
        string expectedMethod, bool instrumentInterpreter)
    {
        string tracePath = Path.GetFullPath(Path.Combine(info.LogPath, traceFileName));
        Assert.True(File.Exists(tracePath), $"PGO trace {tracePath} was not created");

        // The untrimmed IL assemblies next to the app (bin/<Config>/<TFM>) share the MVID of the served
        // webcil, so dotnet-pgo can resolve the interpreter events against them.
        string referenceDir = Path.Combine(_projectDir, "bin", config.ToString(), DefaultTargetFrameworkForBlazor);
        Assert.True(Directory.Exists(referenceDir), $"Reference assembly directory {referenceDir} was not found");

        string discoveryArgs = instrumentInterpreter ? "" :
            $"--include-interpreted-rundown --include-methods \"\\.{Regex.Escape(expectedMethod)}\\(\"";
        JsonElement[] methods = CreateMibc(info, tracePath, referenceDir, "pgo", discoveryArgs).Methods;
        if (!instrumentInterpreter)
        {
            JsonElement presence = Assert.Single(methods);
            Assert.Contains("." + expectedMethod + "(", presence.GetProperty("Method").GetString(), StringComparison.Ordinal);
            Assert.False(presence.TryGetProperty("InstrumentationData", out _), presence.ToString());
            Assert.False(presence.TryGetProperty("ExclusiveWeight", out _), presence.ToString());

            return;
        }
        JsonElement method = Assert.Single(methods
            .Where(element => element.TryGetProperty("InstrumentationData", out JsonElement instrumentation) &&
                instrumentation.EnumerateArray().Any(record =>
                    record.GetProperty("InstrumentationKind").GetString() is not ("Version" or "NumRuns"))));
        Assert.Contains("." + expectedMethod + "(", method.GetProperty("Method").GetString(), StringComparison.Ordinal);
        JsonElement entry = Assert.Single(method.GetProperty("InstrumentationData").EnumerateArray()
            .Where(element => element.GetProperty("InstrumentationKind").GetString() is not ("Version" or "NumRuns")));
        Assert.Equal("BasicBlockIntCount", entry.GetProperty("InstrumentationKind").GetString());
        Assert.Equal(0, entry.GetProperty("ILOffset").GetInt32());
        Assert.Equal(5, entry.GetProperty("Data").GetInt64());
        Assert.DoesNotContain(methods, element => element.GetRawText().Contains("BasicBlockLongCount", StringComparison.Ordinal));
    }
}
