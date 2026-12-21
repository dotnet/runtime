// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.NET.Sdk.WebAssembly;
using Xunit;
using Xunit.Abstractions;

#nullable enable

namespace Wasm.Build.Tests;

public class ModuleConfigTests : WasmTemplateTestsBase
{
    public ModuleConfigTests(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
        : base(output, buildContext)
    {
    }

    [Fact]
    public async Task ConfigLoadedCallbacks()
    {
        Configuration config = Configuration.Debug;
        ProjectInfo info = CopyTestAsset(config, false, TestAsset.WasmBasicTestApp, "ModuleConfigTests_ConfigLoadedCallbacks");
        PublishProject(info, config);

        var result = await RunForPublishWithWebServer(new BrowserRunOptions(
            Configuration: config,
            TestScenario: "ConfigLoadedCallbacks"
        ));

        string[] expected = ["ConfigLoaded: first", "ConfigLoaded: second", "ConfigLoaded: ready"];
        Assert.Equal(expected, result.TestOutput.Where(message => message.StartsWith("ConfigLoaded:", StringComparison.Ordinal)));
    }

    [Theory, TestCategory("no-workload")]
    [InlineData("null")]
    [InlineData("undefined")]
    public async Task ReadyCallbackRejectsWithoutReason(string reason)
    {
        const Configuration config = Configuration.Release;
        ProjectInfo info = CopyTestAsset(config, false, TestAsset.WasmBasicTestApp, "ReadyCallbackRejects",
            extraProperties: "<WasmBuildNative>false</WasmBuildNative><PublishReadyToRun>false</PublishReadyToRun>");
        UpdateFile(Path.Combine("wwwroot", "main.js"), $$"""
            import { dotnet } from "./_framework/dotnet.js";

            const notifications = [];
            dotnet.withConfig({ logExitCode: true })
                .withModuleConfig({ onExit: code => notifications.push(code) })
                .withDotnetReady(() => Promise.reject({{reason}}));
            try {
                await dotnet.create();
                throw new Error("Expected dotnet.create() to reject");
            } catch (error) {
                if (error?.status !== 1) {
                    throw error;
                }
                globalThis.exitNotifications = notifications;
            }
            """);
        PublishProject(info, config, new PublishOptions(AssertAppBundle: false));

        await RunForPublishWithWebServer(new BrowserRunOptions(config, ExpectedExitCode: 1)
        {
            ExecuteAfterLoaded = async (_, page) =>
            {
                await page.WaitForFunctionAsync("globalThis.exitNotifications !== undefined", options: new() { Timeout = 60_000 });
                Assert.Empty(await page.EvaluateAsync<int[]>("globalThis.exitNotifications"));
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DownloadProgressFinishes(bool failAssemblyDownload)
    {
        Configuration config = Configuration.Debug;
        ProjectInfo info = CopyTestAsset(config, false, TestAsset.WasmBasicTestApp, $"ModuleConfigTests_DownloadProgressFinishes_{failAssemblyDownload}");
        PublishProject(info, config);

        var result = await RunForPublishWithWebServer(new BrowserRunOptions(
            Configuration: config,
            TestScenario: "DownloadResourceProgressTest",
            BrowserQueryString: new NameValueCollection { {"failAssemblyDownload", failAssemblyDownload.ToString().ToLowerInvariant() } }
        ));
        Assert.Contains("onDotnetReady called", result.TestOutput);
        Assert.True(
            result.TestOutput.Any(m => m.Contains("DownloadResourceProgress: Finished")),
            "The download progress test didn't emit expected error message"
        );
        Assert.True(
            result.ConsoleOutput.Any(m => m.Contains("Retrying download")) == failAssemblyDownload,
            failAssemblyDownload
                ? "The download progress test didn't emit expected message about retrying download"
                : "The download progress test did emit unexpected message about retrying download"
        );
        Assert.False(
            result.ConsoleOutput.Any(m => m.Contains("Retrying download (2)")),
            "The download progress test did emit unexpected message about second download retry"
        );
        Assert.Equal(failAssemblyDownload, result.TestOutput.Any(m => m.StartsWith("Throw error instead of downloading resource", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task DownloadRetryRecoversFromFailure()
    {
        Configuration config = Configuration.Release;
        ProjectInfo info = CopyTestAsset(config, false, TestAsset.WasmBasicTestApp, "ModuleConfigTests_DownloadRetryRecoversFromFailure");
        PublishProject(info, config);

        string frameworkDir = GetBinFrameworkDir(config, forPublish: true);
        WasmSdkBasedProjectProvider provider = GetProvider<WasmSdkBasedProjectProvider>();
        AssetsData assets = (AssetsData)provider.GetBootJson(provider.GetBootConfigPath(frameworkDir)).resources;
        WebcilAsset? bundle = assets.coreAssembly.SingleOrDefault(asset => asset.isBundle == true);

        var result = await RunForPublishWithWebServer(new BrowserRunOptions(
            Configuration: config,
            TestScenario: "DownloadResourceProgressTest",
            BrowserQueryString: new NameValueCollection { {"failAssemblyDownload", "true" } }
        ));
        Assert.Contains("onDotnetReady called", result.TestOutput);
        if (bundle is not null)
        {
            string failedDownload = Assert.Single(result.TestOutput, m => m.StartsWith("Throw error instead of downloading resource", StringComparison.Ordinal));
            Assert.Equal($"Throw error instead of downloading resource: {bundle.name}", failedDownload);
        }
        Assert.True(
            result.TestOutput.Any(m => m.Contains("DownloadResourceProgress: Finished")),
            "Download progress didn't finish after retries"
        );
        Assert.True(
            result.ConsoleOutput.Any(m => m.Contains("Retrying download")),
            "Expected retry log message was not emitted"
        );
        Assert.False(
            result.ConsoleOutput.Any(m => m.Contains("Retrying download (2)")),
            "Second retry should not be needed since first retry succeeds"
        );
    }

    [Fact, TestCategory("bundler-friendly")]
    public async Task OutErrOverrideWorks()
    {
        Configuration config = Configuration.Debug;
        ProjectInfo info = CopyTestAsset(config, false, TestAsset.WasmBasicTestApp, "ModuleConfigTests_OutErrOverrideWorks");
        PublishProject(info, config);

        var result = await RunForPublishWithWebServer(new BrowserRunOptions(
            Configuration: Configuration.Debug,
            TestScenario: "OutErrOverrideWorks"
        ));
        Assert.True(
            result.ConsoleOutput.Any(m => m.Contains("Emscripten out override works!")),
            "Emscripten out override doesn't work"
        );
        Assert.True(
            result.ConsoleOutput.Any(m => m.Contains("Emscripten err override works!")),
            "Emscripten err override doesn't work"
        );
    }

    [Theory]
    [InlineData("not-found", false)]
    [InlineData("network", false)]
    [InlineData("not-found", true)]
    [InlineData("network", true)]
    [InlineData("none", false)]
    public async Task NativeSymbolsDownloadDoesNotHang(string failure, bool ignorePdbLoadErrors)
    {
        Configuration config = Configuration.Release;
        ProjectInfo info = CopyTestAsset(
            config, aot: false, TestAsset.WasmBasicTestApp,
            $"NativeSymbolsDownload_{failure}_{ignorePdbLoadErrors}",
            extraProperties: "<WasmEmitSymbolMap>true</WasmEmitSymbolMap><WasmBuildNative>false</WasmBuildNative>");
        PublishProject(info, config, new PublishOptions(
            AssertAppBundle: false,
            ExtraMSBuildArgs: "-p:WasmFingerprintAssets=true"));

        bool expectSuccess = failure is "none" || (failure is "not-found" && ignorePdbLoadErrors);
        var result = await RunForPublishWithWebServer(new BrowserRunOptions(
            Configuration: config,
            TestScenario: "NativeSymbolsDownload",
            ExpectedExitCode: expectSuccess ? 0 : 1,
            BrowserQueryString: new NameValueCollection
            {
                { "failure", failure },
                { "ignorePdbLoadErrors", ignorePdbLoadErrors.ToString().ToLowerInvariant() }
            }));

        Assert.Equal("Native symbols fetch: force-cache", Assert.Single(
            result.TestOutput.Where(message => message.StartsWith("Native symbols fetch:", StringComparison.Ordinal))));
        Assert.Equal(expectSuccess, result.TestOutput.Contains("Native symbols startup completed"));
        if (!expectSuccess)
        {
            Assert.Contains(result.ConsoleOutput, message => message.Contains("Failed to load resource 'dotnet.native.", StringComparison.Ordinal));
        }
    }

    [Fact, TestCategory("bundler-friendly")]
    public async Task AssetIntegrity()
    {
        Configuration config = Configuration.Debug;
        ProjectInfo info = CopyTestAsset(config, false, TestAsset.WasmBasicTestApp, $"AssetIntegrity");
        PublishProject(info, config);

        var result = await RunForPublishWithWebServer(new BrowserRunOptions(
            Configuration: config,
            TestScenario: "AssetIntegrity"
        ));
        Assert.False(
            result.TestOutput.Any(m => !m.Contains(".js") && !m.Contains(".json") && m.Contains("has integrity ''")),
            "There are assets without integrity hash"
        );
    }

	[Theory, TestCategory("no-workload")]
	[InlineData(false, null, null, true, true)]
	[InlineData(true, null, null, true, true)]
	[InlineData(false, true, null, true, true)]
	[InlineData(true, true, null, true, true)]
	[InlineData(false, false, null, true, true)]
	[InlineData(true, false, null, true, true)]
	[InlineData(false, true, true, true, true)]
	[InlineData(true, false, false, true, true)]
	[InlineData(true, null, null, false, true)]
	[InlineData(true, true, null, false, true)]
	[InlineData(true, null, null, true, false)]
	public async Task FetchIntegrityConfiguration(bool publish, bool? enableIntegrityCheck, bool? disableIntegrityCheck, bool fingerprintAssets, bool preloadAssets)
	{
		Configuration config = Configuration.Debug;
		ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.WasmBasicTestApp, "FetchIntegrity");
		string args = $"-p:WasmFingerprintAssets={fingerprintAssets.ToString().ToLowerInvariant()} -p:WasmPreloadAssets={preloadAssets.ToString().ToLowerInvariant()}";
		if (enableIntegrityCheck is bool enable)
		{
			args += $" -p:WasmEnableIntegrityCheck={enable.ToString().ToLowerInvariant()}";
		}
		if (publish)
		{
			PublishProject(info, config, new PublishOptions(AssertAppBundle: fingerprintAssets, ExtraMSBuildArgs: args));
		}
		else
		{
			BuildProject(info, config, new BuildOptions(ExtraMSBuildArgs: args));
		}
		AssertWasmEndpointIntegrity(config, publish);
		string frameworkDir = GetBinFrameworkDir(config, forPublish: publish);
		WasmSdkBasedProjectProvider provider = GetProvider<WasmSdkBasedProjectProvider>();
		AssetsData assets = (AssetsData)provider.GetBootJson(provider.GetBootConfigPath(frameworkDir)).resources;
		WebcilAsset managedAsset = assets.coreAssembly.SingleOrDefault(asset => asset.isBundle == true)
			?? Assert.Single(assets.coreAssembly, asset => asset.virtualPath == $"System.Private.CoreLib{ProjectProviderBase.WasmAssemblyExtension}");

		var query = new NameValueCollection();
		if (disableIntegrityCheck is bool disable)
		{
			query.Add("disableIntegrityCheck", disable.ToString().ToLowerInvariant());
		}
		var options = new BrowserRunOptions(config, TestScenario: "FetchIntegrity", BrowserQueryString: query);
		RunResult result = publish
			? await RunForPublishWithWebServer(options)
			: await RunForBuildWithDotnetRun(options);
		string[] preloads = result.TestOutput.Where(message => message.StartsWith("HTML preload integrity: ", StringComparison.Ordinal)).ToArray();
		Assert.Equal(preloadAssets ? 1 : 0, preloads.Length);
		Assert.All(preloads, message => Assert.StartsWith("HTML preload integrity: yes ", message, StringComparison.Ordinal));
		string[] imports = result.TestOutput.Where(message => message.StartsWith("Import-map integrity: ", StringComparison.Ordinal)).ToArray();
		if (fingerprintAssets || !publish)
		{
			Assert.Contains(imports, message => message.EndsWith("/dotnet.js", StringComparison.Ordinal));
		}
		Assert.All(imports, message => Assert.StartsWith("Import-map integrity: yes ", message, StringComparison.Ordinal));
		bool expectIntegrity = disableIntegrityCheck is bool disableOverride ? !disableOverride : enableIntegrityCheck ?? false;
		foreach (string phase in new[] { "prefetch", "create" })
		{
			string prefix = $"Fetch integrity ({phase}): ";
			string[] fetches = result.TestOutput.Where(message => message.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
			string nativeFetch = Assert.Single(fetches.Where(message => message.Contains("/dotnet.native", StringComparison.Ordinal)));
			Assert.Equal(!fingerprintAssets, nativeFetch.EndsWith("/dotnet.native.wasm", StringComparison.Ordinal));
			Assert.Single(fetches, message => message.EndsWith($"/{managedAsset.name}", StringComparison.Ordinal));
			string expected = prefix + (expectIntegrity ? "yes " : "no ");
			Assert.All(fetches, message => Assert.StartsWith(expected, message, StringComparison.Ordinal));
		}
	}

    [Fact]
    public async Task BufferedAssetsTest()
    {
        Configuration config = Configuration.Debug;
        ProjectInfo info = CopyTestAsset(
            config,
            aot: false,
            TestAsset.WasmBasicTestApp,
            "ModuleConfigTests_BufferedAssetsTest",
            extraProperties: "<WasmEmitSymbolMap>true</WasmEmitSymbolMap>");
        PublishProject(info, config, new PublishOptions(AssertAppBundle: false));
        await RunForPublishWithWebServer(new BrowserRunOptions(
            Configuration: config,
            TestScenario: "BufferedAssetsTest"
        ));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [TestCategory("native")]
    public void SymbolMapFileEmitted(bool isPublish)
        => SymbolMapFileEmittedCore(emitSymbolMap: true, isPublish);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SymbolMapFileNotEmitted(bool isPublish)
        => SymbolMapFileEmittedCore(emitSymbolMap: false, isPublish);

    [Fact]
    public void RuntimePackSymbolMapMatchesFinalWasm()
    {
        (byte[] wasmBytes, byte[] symbolsBytes) = ReadRuntimePackNativeSymbols();
        NativeWasmSymbolMapInfo info = NativeWasmSymbolMapValidator.Validate(wasmBytes, symbolsBytes);

        Assert.True(info.ImportedFunctionCount > 0);
        Assert.Equal(info.DefinedFunctionCount, info.CodeFunctionCount);
        Assert.Equal(info.ImportedFunctionCount + info.DefinedFunctionCount, info.Symbols.Count);
        Assert.Equal(
            "InterpExecMethod(InterpreterFrame*, InterpMethodContextFrame*, InterpThreadContext*, ExceptionClauseArgs*)",
            Assert.Single(info.Symbols, entry => entry.Value.StartsWith("InterpExecMethod(", StringComparison.Ordinal)).Value);
        Assert.Contains(info.Symbols, entry => entry.Value == "ExecuteInterpretedMethod");
        Assert.Contains(
            info.Symbols,
            entry => entry.Value.StartsWith("ExecuteInterpretedMethodWithArgs_PortableEntryPoint(", StringComparison.Ordinal));
        Assert.Contains(info.Symbols, entry => Regex.IsMatch(entry.Value, @"^non-virtual thunk to .+_\d+$"));
        Assert.DoesNotContain(info.Symbols, entry => entry.Value.Contains("WasmR2RToInterpreterThunk", StringComparison.Ordinal));
        // callhelpers.o links the runtime's portable entry point thunks from the same node as the R2R images.
        Assert.Contains(info.Symbols, entry => entry.Value.StartsWith("WasmInterpreterToCompiledCodeThunk(", StringComparison.Ordinal));

        int browserHostIndex = info.FunctionExports["BrowserHost_InitializeDotnet"];
        Assert.Equal("BrowserHost_InitializeDotnet", info.Symbols[browserHostIndex]);

        int mallocIndex = info.FunctionExports["malloc"];
        Assert.Equal("emscripten_builtin_malloc", info.Symbols[mallocIndex]);
    }

    [Fact]
    public void RuntimePackSymbolMapRejectsIndexAndIdentityMismatches()
    {
        (byte[] wasmBytes, byte[] symbolsBytes) = ReadRuntimePackNativeSymbols();
        string wasmIntegrity = NativeWasmSymbolMapValidator.ComputeIntegrity(wasmBytes);
        string symbolsIntegrity = NativeWasmSymbolMapValidator.ComputeIntegrity(symbolsBytes);

        byte[] shiftedSymbols = Encoding.UTF8.GetBytes(
            string.Join(
                Environment.NewLine,
                Encoding.UTF8.GetString(symbolsBytes)
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(line =>
                    {
                        int separator = line.IndexOf(':');
                        int index = int.Parse(line.AsSpan(0, separator));
                        return $"{index + 1}:{line[(separator + 1)..].TrimEnd('\r')}";
                    })) +
            Environment.NewLine);

        InvalidDataException shiftedException = Assert.Throws<InvalidDataException>(
            () => NativeWasmSymbolMapValidator.Validate(
                wasmBytes,
                shiftedSymbols,
                wasmIntegrity,
                NativeWasmSymbolMapValidator.ComputeIntegrity(shiftedSymbols)));
        Assert.Contains("expected absolute function index 0", shiftedException.Message);

        byte[] staleWasm = (byte[])wasmBytes.Clone();
        staleWasm[^1] ^= 1;
        InvalidDataException staleWasmException = Assert.Throws<InvalidDataException>(
            () => NativeWasmSymbolMapValidator.Validate(staleWasm, symbolsBytes, wasmIntegrity, symbolsIntegrity));
        Assert.Contains("Wasm SHA-256 mismatch", staleWasmException.Message);

        byte[] staleSymbols = (byte[])symbolsBytes.Clone();
        staleSymbols[^2] ^= 1;
        InvalidDataException staleSymbolsException = Assert.Throws<InvalidDataException>(
            () => NativeWasmSymbolMapValidator.Validate(wasmBytes, staleSymbols, wasmIntegrity, symbolsIntegrity));
        Assert.Contains("symbol map SHA-256 mismatch", staleSymbolsException.Message);
    }

    private static (byte[] WasmBytes, byte[] SymbolsBytes) ReadRuntimePackNativeSymbols()
    {
        string runtimePackVersion = s_buildEnv.GetRuntimePackVersion(DefaultTargetFramework);
        string packagePath = Path.Combine(
            s_buildEnv.BuiltNuGetsPath,
            $"Microsoft.NETCore.App.Runtime.browser-wasm.{runtimePackVersion}.nupkg");

        using ZipArchive package = ZipFile.OpenRead(packagePath);
        var runtimePack = new RuntimePackAssets(packagePath, package);
        return (
            runtimePack.ReadBytes(RuntimePackAssets.GetNativePath("dotnet.native.wasm")),
            runtimePack.ReadBytes(RuntimePackAssets.GetNativePath("dotnet.native.js.symbols")));
    }

    private void SymbolMapFileEmittedCore(bool emitSymbolMap, bool isPublish)
    {
        Configuration config = Configuration.Release;
        string extraProperties =
            $"<WasmEmitSymbolMap>{emitSymbolMap.ToString().ToLowerInvariant()}</WasmEmitSymbolMap>" +
            "<WasmBuildNative>false</WasmBuildNative>";

        ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.WasmBasicTestApp,
            $"SymbolMapFile_{emitSymbolMap}_{isPublish}", extraProperties: extraProperties);

        if (isPublish)
            PublishProject(info, config, new PublishOptions(AssertAppBundle: false));
        else
            BuildProject(info, config, new BuildOptions(AssertAppBundle: false));

        // Locate the emitted symbols file. With CopyToOutputDirectory=Never, framework files are
        // no longer in bin/_framework during build: the native symbols file lives in
        // obj/{config}/{tfm}/wasm/for-build/ (native rebuild) and the materialized copy ends up
        // in obj/{config}/{tfm}/fx/{name}/_framework/. The publish path still has them in
        // bin/{config}/{tfm}/publish/wwwroot/_framework/.
        // The file may be fingerprinted (e.g. dotnet.native.<hash>.js.symbols), so use a glob.
        const string symbolsPattern = "dotnet.native*.js.symbols";
        string? symbolsFile;
        if (isPublish)
        {
            string frameworkDir = GetBinFrameworkDir(config, forPublish: true);
            symbolsFile = Directory.EnumerateFiles(frameworkDir, symbolsPattern).SingleOrDefault();
        }
        else
        {
            string objDir = Path.Combine(_projectDir, "obj", config.ToString(), DefaultTargetFramework);
            string fxBaseDir = Path.Combine(objDir, "fx");
            string[] searchDirs = [
                Path.Combine(objDir, "wasm", "for-build"),
                .. Directory.Exists(fxBaseDir)
                    ? Directory.GetDirectories(fxBaseDir).Select(d => Path.Combine(d, "_framework"))
                    : Array.Empty<string>()
            ];
            symbolsFile = searchDirs
                .Where(Directory.Exists)
                .SelectMany(d => Directory.EnumerateFiles(d, symbolsPattern))
                .SingleOrDefault();
        }

        Assert.Equal(emitSymbolMap, symbolsFile is not null);
        if (!emitSymbolMap || !isPublish)
            return;

        string symbolsPath = Assert.IsType<string>(symbolsFile);
        string frameworkDirectory = GetBinFrameworkDir(config, forPublish: true);
        WasmSdkBasedProjectProvider provider = GetProvider<WasmSdkBasedProjectProvider>();
        BootJsonData bootJson = provider.GetBootJson(provider.GetBootConfigPath(frameworkDirectory));
        AssetsData assets = Assert.IsType<AssetsData>(bootJson.resources);
        SymbolsAsset symbolAsset = Assert.Single(assets.wasmSymbols);
        WasmAsset wasmAsset = Assert.Single(assets.wasmNative);

        Assert.Equal(Path.GetFileName(symbolsPath), symbolAsset.name);
        Assert.StartsWith("sha256-", symbolAsset.hash);
        Assert.StartsWith("sha256-", wasmAsset.hash);
        string wasmPath = Path.Combine(frameworkDirectory, wasmAsset.name);
        NativeWasmSymbolMapValidator.Validate(
            wasmPath,
            symbolsPath,
            expectedWasmIntegrity: wasmAsset.hash,
            expectedSymbolsIntegrity: symbolAsset.hash);
    }
}
