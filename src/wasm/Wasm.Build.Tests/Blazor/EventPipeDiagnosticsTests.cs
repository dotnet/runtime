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
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.NET.Sdk.WebAssembly;
using Microsoft.Playwright;
using Xunit;
using Xunit.Abstractions;

#nullable enable

namespace Wasm.Build.Tests.Blazor;

public partial class EventPipeDiagnosticsTests : BlazorWasmTestBase
{
    private static readonly string uploadPattern = "^[a-zA-Z0-9_]+\\.nettrace$";

    // Generous enough for a slow CI machine, but far below the Helix work item budget so a stuck
    // collection is reported as a test failure instead of killing the whole work item.
    private static readonly TimeSpan s_traceCollectionTimeout = TimeSpan.FromMinutes(3);

    public EventPipeDiagnosticsTests(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
        : base(output, buildContext)
    {
        _enablePerTestCleanup = true;
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [TestCategory("no-workload")]
    public async Task ManagedDiagnosticsInTrimmedPublish(bool eventSourceSupport, bool metricsSupport)
    {
        const Configuration Config = Configuration.Release;
        string extraProperties = $"""
            <EnableDiagnostics>false</EnableDiagnostics>
            <EventSourceSupport>{(eventSourceSupport ? "true" : "false")}</EventSourceSupport>
            <MetricsSupport>{(metricsSupport ? "true" : "false")}</MetricsSupport>
            <PublishTrimmed>true</PublishTrimmed>
            <PublishReadyToRun>false</PublishReadyToRun>
            <WasmBuildNative>false</WasmBuildNative>
            """;
        ProjectInfo info = CopyTestAsset(Config, aot: false, TestAsset.BlazorBasicTestApp,
            $"blazor_trim_diagnostics_{eventSourceSupport}_{metricsSupport}", extraProperties: extraProperties);
        File.Copy(Path.Combine(BuildEnvironment.TestAssetsPath, "BlazorProbes", "ManagedListenerProbe.cs"),
            Path.Combine(_projectDir, "ManagedListenerProbe.cs"));
        UpdateFile("Program.cs", new Dictionary<string, string>
        {
            ["var builder"] = "ManagedListenerProbe.Run();\nManagedListenerProbe.RunMetrics();\n\nvar builder"
        });

        BlazorPublish(info, Config, new PublishOptions(UseCache: false, AssertAppBundle: false));

        if (!eventSourceSupport)
        {
            string linkedCoreLib = Path.Combine(_projectDir, "obj", Config.ToString(), DefaultTargetFrameworkForBlazor, "linked", "System.Private.CoreLib.dll");
            Assert.False(HasTypeDefinition(linkedCoreLib, "System.Diagnostics.Tracing", "NativeRuntimeEventSource"),
                $"NativeRuntimeEventSource was not trimmed from {linkedCoreLib}.");
        }

        RunResult result = await RunForPublishWithWebServer(new BlazorRunOptions(Config));
        Assert.Contains(result.ConsoleOutput, message => message.Contains($"Managed listener received event: {eventSourceSupport}", StringComparison.Ordinal));
        Assert.Contains(result.ConsoleOutput, message => message.Contains($"Managed listener received measurement: {(metricsSupport ? 7 : 0)}", StringComparison.Ordinal));
    }

    private static bool HasTypeDefinition(string assemblyPath, string typeNamespace, string typeName)
    {
        using FileStream stream = File.OpenRead(assemblyPath);
        using PEReader peReader = new(stream);
        MetadataReader reader = peReader.GetMetadataReader();
        return reader.TypeDefinitions.Any(handle =>
        {
            TypeDefinition type = reader.GetTypeDefinition(handle);
            return reader.StringComparer.Equals(type.Namespace, typeNamespace) && reader.StringComparer.Equals(type.Name, typeName);
        });
    }

    [Theory]
    [InlineData(Configuration.Debug, false)]
    [InlineData(Configuration.Release, false)]
    public Task BlazorEventPipeTestWithCpuSamples(Configuration config, bool aot)
        => BlazorEventPipeTestWithCpuSamplesCore(config, aot, readyToRun: false);

    [Theory]
    [InlineData(Configuration.Debug)]
    [InlineData(Configuration.Release)]
    [TestCategory("no-workload")]
    public Task BlazorEventPipeTestWithCpuSamplesReadyToRun(Configuration config)
        => BlazorEventPipeTestWithCpuSamplesCore(config, aot: false, readyToRun: true);

    private async Task BlazorEventPipeTestWithCpuSamplesCore(Configuration config, bool aot, bool readyToRun)
    {
        string extraProperties = $@"
                <WasmPerformanceInstrumentation>all</WasmPerformanceInstrumentation>
                <EnableDiagnostics>true</EnableDiagnostics>
                <WasmDebugLevel>0</WasmDebugLevel>
                <PublishReadyToRun>{(readyToRun ? "true" : "false")}</PublishReadyToRun>
                <PublishTrimmed>false</PublishTrimmed>
                <WBTDevServer>true</WBTDevServer>
            ";
        if (readyToRun)
            extraProperties += "<AllowUnsafeBlocks>true</AllowUnsafeBlocks>";

        ProjectInfo info = CopyTestAsset(config, aot, TestAsset.BlazorBasicTestApp,
            readyToRun ? "blazor_cpu_samples_r2r" : "blazor_cpu_samples_interp",
            extraProperties: extraProperties,
            extraItems: $"""<WasmEnvironmentVariable Include="DOTNET_EventPipeThreadSamplingRate" Value="{int.MaxValue}" />""");

        UpdateCounterPage(useCpuSamplingTarget: true);
        if (readyToRun)
            AddCpuSamplingScenarios();

        string extraBuildArgs = readyToRun
            ? $"{GetR2RBuildArgs(config)} -p:UsingBrowserRuntimeWorkload=false"
            : string.Empty;
        (_, string publishOutput) = BlazorPublish(info, config, new PublishOptions(
            UseCache: false,
            AssertAppBundle: false,
            ExtraMSBuildArgs: extraBuildArgs));

        if (readyToRun && config == Configuration.Release)
        {
            Assert.DoesNotContain("Linking browser WASM", publishOutput);
            string frameworkDir = GetBlazorBinFrameworkDir(config, forPublish: true);
            var bootConfig = _provider.GetBootJson(_provider.GetBootConfigPath(frameworkDir));
            var wasm = Assert.Single(Assert.IsType<AssetsData>(bootConfig.resources).wasmNative);
            var runtimePack = new RuntimePackAssets(Assert.IsType<string>(ProjectProviderBase.TryGetRuntimePackDirFromBuildOutput(publishOutput)));
            string expected = RuntimePackAssets.GetPrelinkedNativePath("dotnet.native.wasm", diagnostics: true);
            using FileStream actual = File.OpenRead(Path.Combine(frameworkDir, wasm.name));
            Assert.Equal(SHA256.HashData(runtimePack.ReadBytes(expected)), SHA256.HashData(actual));
        }

        async Task CollectCpuSamplesTest(IPage page)
        {
            await SetupCounterPage(page, "cpuprofile.nettrace", "collectCpuSamples", uploadTrace: false);
            await ClickAndCollect(page, Path.Combine(info.LogPath, "cpuprofile.nettrace"));
        }

        var runOptions = new BlazorRunOptions(
            Configuration: config,
            Test: CollectCpuSamplesTest,
            TimeoutSeconds: 60,
            CheckCounter: false);

        await RunForPublishWithWebServer(runOptions);

        bool sampledMethodFound = false;
        bool readyToRunMethodFound = false;
        bool reversePInvokeMethodFound = false;
        using (var source = TraceLog.OpenOrConvert(ConvertTrace(info, "cpuprofile.nettrace")))
        {
            sampledMethodFound = source.CallStacks.Any(stack => stack.CodeAddress.FullMethodName.StartsWith(
                "BlazorBasicTestApp.Pages.Counter.CpuSamplingTarget(", StringComparison.Ordinal) &&
                (!readyToRun || (stack.CodeAddress.Address & 0x80000000UL) != 0));
            if (!sampledMethodFound)
            {
                foreach (var stack in source.CallStacks)
                {
                    _testOutput.WriteLine($"Stack: {stack.CodeAddress.FullMethodName}");
                }
            }

            readyToRunMethodFound = source.CodeAddresses.Any(address => address.FullMethodName.StartsWith("System.Buffer.Memmove(", StringComparison.Ordinal));
            if (readyToRun)
            {
                reversePInvokeMethodFound = source.CallStacks.Any(stack => stack.CodeAddress.FullMethodName.StartsWith(
                    "BlazorBasicTestApp.CpuSamplingScenarios.ReversePInvokeTarget(", StringComparison.Ordinal) &&
                    (stack.CodeAddress.Address & 0x80000000UL) != 0);
            }
        }

        Assert.True(sampledMethodFound, readyToRun
            ? "The cpuprofile.nettrace should contain a Wasm virtual-IP stack frame for the R2R 'Counter.CpuSamplingTarget' method"
            : "The cpuprofile.nettrace should contain stack frames for the 'Counter.CpuSamplingTarget' method");
        if (readyToRun)
            Assert.True(reversePInvokeMethodFound, "The cpuprofile.nettrace should contain a Wasm virtual-IP stack frame for the R2R reverse P/Invoke entry samplepoint");
        if (!readyToRun)
        {
            Assert.True(readyToRunMethodFound, "The cpuprofile.nettrace should contain rundown information for the ReadyToRun 'System.Buffer.Memmove' method");
        }
    }

    [Theory]
    [InlineData(Configuration.Debug)]
    [InlineData(Configuration.Release)]
    public async Task BlazorEventPipeTestWithInterpPgo(Configuration config)
    {
        // Disabling ReadyToRun isolates ordinary interpreter fallback from compiled bodies.
        // The SDK instrumentation property remains reserved for ReadyToRun producer publishes.
        string extraProperties = @"
                <EnableDiagnostics>true</EnableDiagnostics>
                <WasmDebugLevel>0</WasmDebugLevel>
                <WasmEnableThreads>false</WasmEnableThreads>
                <PublishReadyToRun>false</PublishReadyToRun>
                <PublishTrimmed>false</PublishTrimmed>
                <WBTDevServer>true</WBTDevServer>
            ";
        string extraItems = """
            <WasmEnvironmentVariable Include="DOTNET_InterpPGO" Value="1" />
            <WasmEnvironmentVariable Include="DOTNET_InterpPGOMethods" Value="*Counter:IncrementCount" />
            """;

        ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.BlazorBasicTestApp, "blazor_interp_pgo", extraProperties: extraProperties, extraItems: extraItems);

        UpdateCounterPage();

        BuildProject(info, config, new BuildOptions(AssertAppBundle: false));

        async Task CollectInterpPgoTest(IPage page)
        {
            await SetupCounterPage(page, "pgo.nettrace", "collectPgoTrace");
            await ClickAndCollect(page);
            Assert.Equal("1", await page.EvaluateAsync<string>(
                "globalThis.getDotnetRuntime(0).getConfig().environmentVariables.DOTNET_InterpPGO ?? ''"));
            Assert.Equal("Current count: 5", await page.Locator("p[role='status']").InnerHTMLAsync());
        }

        await RunForBuildWithDotnetRun(new BlazorRunOptions(
            Configuration: config,
            Test: CollectInterpPgoTest,
            TimeoutSeconds: 60,
            CheckCounter: false,
            ServerEnvironment: new Dictionary<string, string>
            {
                ["DEVSERVER_UPLOAD_PATH"] = info.LogPath,
                ["DEVSERVER_UPLOAD_PATTERN"] = uploadPattern
            }
        ));

        ValidateInterpPgoTrace(info, config, "pgo.nettrace", "IncrementCount");
    }

    [Fact]
    public async Task BlazorEventPipeTestWithMetrics()
    {
        string extraProperties = @"
                <EnableDiagnostics>true</EnableDiagnostics>
                <EventSourceSupport>true</EventSourceSupport>
                <MetricsSupport>true</MetricsSupport>
                <WBTDevServer>true</WBTDevServer>
            ";

        ProjectInfo info = CopyTestAsset(Configuration.Release, aot: false, TestAsset.BlazorBasicTestApp, "blazor_metrics", extraProperties: extraProperties);

        UpdateCounterPage();
        BuildProject(info, Configuration.Release, new BuildOptions(AssertAppBundle: false));

        async Task CollectMetricsTest(IPage page)
        {
            await SetupCounterPage(page, "metrics.nettrace", "collectMetrics");
            await ClickAndCollect(page);
        }

        // Run the test using the custom handler
        await RunForBuildWithDotnetRun(new BlazorRunOptions(
            Configuration: Configuration.Release,
            Test: CollectMetricsTest,
            TimeoutSeconds: 60,
            CheckCounter: false,
            ServerEnvironment: new Dictionary<string, string>
            {
                ["DEVSERVER_UPLOAD_PATH"] = info.LogPath,
                ["DEVSERVER_UPLOAD_PATTERN"] = uploadPattern
            }
        ));

        var actualInstruments = ExtractInstrumentNames(info, "metrics.nettrace");
        var expectedInstruments = new[]
        {
            "System.Diagnostics.Metrics/instrumentName/dotnet.assembly.count",
            "System.Diagnostics.Metrics/instrumentName/dotnet.exceptions",
            "System.Diagnostics.Metrics/instrumentName/dotnet.gc.collections",
            "System.Diagnostics.Metrics/instrumentName/dotnet.gc.heap.total_allocated",
            "System.Diagnostics.Metrics/instrumentName/dotnet.gc.last_collection.heap.fragmentation.size",
            "System.Diagnostics.Metrics/instrumentName/dotnet.gc.last_collection.heap.size",
            "System.Diagnostics.Metrics/instrumentName/dotnet.gc.last_collection.memory.committed_size",
            "System.Diagnostics.Metrics/instrumentName/dotnet.gc.pause.time",
            "System.Diagnostics.Metrics/instrumentName/dotnet.jit.compilation.time",
            "System.Diagnostics.Metrics/instrumentName/dotnet.jit.compiled_il.size",
            "System.Diagnostics.Metrics/instrumentName/dotnet.jit.compiled_methods",
            "System.Diagnostics.Metrics/instrumentName/dotnet.monitor.lock_contentions",
            "System.Diagnostics.Metrics/instrumentName/dotnet.process.cpu.count",
            "System.Diagnostics.Metrics/instrumentName/dotnet.process.memory.working_set",
            "System.Diagnostics.Metrics/instrumentName/dotnet.thread_pool.queue.length",
            "System.Diagnostics.Metrics/instrumentName/dotnet.thread_pool.thread.count",
            "System.Diagnostics.Metrics/instrumentName/dotnet.thread_pool.work_item.count",
            "System.Diagnostics.Metrics/instrumentName/dotnet.timer.count",
        };

        foreach (var expectedInstrument in expectedInstruments)
        {
            Assert.True(actualInstruments.ContainsKey(expectedInstrument), $"The metrics.nettrace should contain instrument: {expectedInstrument}");
        }
    }

    [Fact]
    public async Task BlazorEventPipeTestWithHeapDump()
    {
        string extraProperties = @"
                <EnableDiagnostics>true</EnableDiagnostics>
                <WBTDevServer>true</WBTDevServer>
            ";

        ProjectInfo info = CopyTestAsset(Configuration.Release, aot: false, TestAsset.BlazorBasicTestApp, "blazor_gc_dump", extraProperties: extraProperties);

        UpdateCounterPage();

        // Build the project
        BuildProject(info, Configuration.Release, new BuildOptions(AssertAppBundle: false));

        // Create a custom test handler that will navigate to Counter page, collect CPU samples,
        // click the button, and upload the trace
        async Task CollectGcDumpTest(IPage page)
        {
            await SetupCounterPage(page, "gcdump.nettrace", "collectGcDump");
            await ClickAndCollect(page);
        }

        // Run the test using the custom handler
        await RunForBuildWithDotnetRun(new BlazorRunOptions(
            Configuration: Configuration.Release,
            Test: CollectGcDumpTest,
            TimeoutSeconds: 60,
            CheckCounter: false,
            ServerEnvironment: new Dictionary<string, string>
            {
                ["DEVSERVER_UPLOAD_PATH"] = info.LogPath,
                ["DEVSERVER_UPLOAD_PATTERN"] = uploadPattern
            }
        ));

        var actualEvents = ExtractEventNames(info, "gcdump.nettrace");
        var expectedEvents = new[]
        {
            "Microsoft-Windows-DotNETRuntime/GC/Start",
            "Microsoft-Windows-DotNETRuntime/GC/Stop",
            "Microsoft-Windows-DotNETRuntime/GC/BulkEdge",
            "Microsoft-Windows-DotNETRuntime/GC/BulkNode",
            "Microsoft-Windows-DotNETRuntime/GC/BulkRootEdge",
            "Microsoft-Windows-DotNETRuntime/Type/BulkType"
        };

        foreach (var expectedEvent in expectedEvents)
        {
            Assert.True(actualEvents.ContainsKey(expectedEvent), $"The metrics.nettrace should contain event: {expectedEvent}");
        }
    }

    private string ConvertTrace(ProjectInfo info, string fileName)
    {
        var traceFilePath = Path.GetFullPath(Path.Combine(info.LogPath, fileName));
        Assert.True(File.Exists(traceFilePath), $"Trace file {traceFilePath} was not created");
        var conversionLog = new StringBuilder();
        using var sw = new StringWriter(conversionLog);
        var options = new TraceLogOptions
        {
            ConversionLog = sw,
        };
        var traceConvertedPath = TraceLog.CreateFromEventTraceLogFile(traceFilePath, null, options);
        _testOutput.WriteLine(conversionLog.ToString());
        Assert.True(File.Exists(traceConvertedPath), $"Trace file {traceConvertedPath} was not created");
        return traceConvertedPath;
    }

    private static Dictionary<string, int> ExtractEventNames(ProjectInfo info, string fileName)
    {
        var dictionary = new Dictionary<string, int>();
        var traceFilePath = Path.GetFullPath(Path.Combine(info.LogPath, fileName));
        using (var source = new EventPipeEventSource(traceFilePath))
        {
            source.Clr.All += (data) =>
            {
                var key = $"{data.ProviderName}/{data.EventName}";
                if (dictionary.ContainsKey(key))
                {
                    dictionary[key] = dictionary[key] + 1;
                }
                else
                {
                    dictionary[key] = 1;
                }
            };
            source.Process();
        }

        return dictionary;
    }

    private static Dictionary<string, int> ExtractInstrumentNames(ProjectInfo info, string fileName)
    {
        var dictionary = new Dictionary<string, int>();
        var traceFilePath = Path.GetFullPath(Path.Combine(info.LogPath, fileName));
        using (var source = new EventPipeEventSource(traceFilePath))
        {
            source.Dynamic.All += (data) =>
            {
                foreach (var arg in data.PayloadNames)
                {
                    var key = $"{data.ProviderName}/{arg}/{data.PayloadByName(arg)}";
                    if (dictionary.ContainsKey(key))
                    {
                        dictionary[key] = dictionary[key] + 1;
                    }
                    else
                    {
                        dictionary[key] = 1;
                    }
                }
            };
            source.Process();
        }

        return dictionary;
    }

    private void UpdateCounterPage(bool useCpuSamplingTarget = false)
    {
        ReplaceFile("CounterTracing.cs", Path.Combine(BuildEnvironment.TestAssetsPath, "BlazorProbes", "CounterTracing.cs"));
        if (useCpuSamplingTarget)
        {
            ReplaceFile("CounterCpuSampling.cs", Path.Combine(BuildEnvironment.TestAssetsPath, "BlazorProbes", "CounterCpuSampling.cs"));
        }

        string increment = useCpuSamplingTarget ? "currentCount = CpuSamplingTarget(currentCount);" : "currentCount++;";
        UpdateFile(Path.Combine("Pages", "Counter.razor"), new Dictionary<string, string>
        {
            ["currentCount++;"] = $"CounterTracing.LogIncrement();\n        {increment}"
        });
    }

    private void AddCpuSamplingScenarios() =>
        ReplaceFile("CpuSamplingScenarios.cs", Path.Combine(BuildEnvironment.TestAssetsPath, "BlazorProbes", "CpuSamplingScenarios.cs"));

    private async Task SetupCounterPage(IPage page, string fileName, string traceMethod, bool uploadTrace = true)
    {
        await Task.Delay(500);
        // Navigate to the Counter page
        await page.Locator("text=Counter").ClickAsync();

        // Verify we're on the Counter page
        var txt = await page.Locator("p[role='status']").InnerHTMLAsync();
        Assert.Equal("Current count: 0", txt);

        string setupTraceCollection = File.ReadAllText(Path.Combine(BuildEnvironment.TestAssetsPath, "BlazorProbes", "setupTraceCollection.js"));
        await page.EvaluateAsync(setupTraceCollection, new { fileName, traceMethod, uploadTrace });
    }

    private async Task ClickAndCollect(IPage page, string? downloadPath = null, int clickCount = 5)
    {
        // A runtime trap never rejects donePromise: the runtime catches it, reports it as a console
        // error and exits non-zero, leaving the promise unsettled forever.
        var runtimeFailed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? lastConsoleError = null;

        void OnPageError(object? sender, string error) => runtimeFailed.TrySetResult(error);
        void OnConsoleMessage(object? sender, IConsoleMessage message)
        {
            if (message.Type == "error")
                lastConsoleError = message.Text;

            Match exit = BrowserRunner.s_exitRegex.Match(message.Text);
            if (exit.Success && exit.Groups["exitCode"].Value != "0")
                runtimeFailed.TrySetResult(lastConsoleError ?? $"the app exited with code {exit.Groups["exitCode"].Value}");
        }

        page.PageError += OnPageError;
        page.Console += OnConsoleMessage;

        try
        {
            Task<IDownload>? downloadTask = downloadPath is null ? null : page.WaitForDownloadAsync();

            // Use void to prevent Playwright from awaiting the returned Promise,
            // so tracing runs in parallel with button clicks below.
            await page.EvaluateAsync(@"void (globalThis.donePromise = globalThis.collectAndUpload())");
            _testOutput.WriteLine($"Installed script: {DateTime.Now.ToString("O")}");

            // Click the button a few times while tracing is running
            for (int i = 0; i < clickCount; i++)
            {
                await page.Locator("text=\"Click me\"").ClickAsync();
                await Task.Delay(10);
            }
            _testOutput.WriteLine($"Done clicking: {DateTime.Now.ToString("O")}");

            var txt2 = await page.Locator("p[role='status']").InnerHTMLAsync();
            Assert.NotEqual("Current count: 0", txt2);

            // Wait for trace collection and upload to complete. EvaluateAsync has no timeout of its
            // own, unlike the Locator calls above, so bound it explicitly.
            Task collected = page.EvaluateAsync(@"globalThis.donePromise");
            Task finished = await Task.WhenAny(collected, runtimeFailed.Task, Task.Delay(s_traceCollectionTimeout));
            if (finished != collected)
            {
                // Tearing down the page faults the pending evaluate; keep that from resurfacing as an
                // unobserved task exception in a later test.
                _ = collected.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

                Assert.Fail(runtimeFailed.Task.IsCompleted
                    ? $"The runtime failed while collecting the trace: {runtimeFailed.Task.Result}"
                    : $"Trace collection did not complete within {s_traceCollectionTimeout.TotalSeconds}s.");
            }

            await collected;
            if (downloadTask is not null && downloadPath is not null)
                await (await downloadTask).SaveAsAsync(downloadPath);
        }
        finally
        {
            page.PageError -= OnPageError;
            page.Console -= OnConsoleMessage;
        }
    }
}
