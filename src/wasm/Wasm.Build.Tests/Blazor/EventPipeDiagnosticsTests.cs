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

public class EventPipeDiagnosticsTests : BlazorWasmTestBase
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
    public async Task TrimmingDisabledManagedDiagnostics(bool eventSourceSupport, bool metricsSupport)
    {
        const Configuration Config = Configuration.Release;
        const string DiagnosticSourceAssembly = "System.Diagnostics.DiagnosticSource.dll";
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

        Assert.True(ContainsMember(DiagnosticSourceAssembly, "System.Diagnostics.Metrics", "Meter"));
        if (metricsSupport)
        {
            Assert.True(ContainsMember(DiagnosticSourceAssembly, "System.Diagnostics", "ActivitySource"));
            Assert.Equal(eventSourceSupport, ContainsMember(DiagnosticSourceAssembly, "System.Diagnostics", "DiagnosticSourceEventSource"));
        }
        Assert.Equal(eventSourceSupport && metricsSupport, ContainsMember(DiagnosticSourceAssembly, "System.Diagnostics.Metrics", "MetricsEventSource"));
        Assert.Equal(eventSourceSupport, ContainsMember("System.Private.CoreLib.dll", "System.Diagnostics.Tracing", "EventPipeEventDispatcher"));
        Assert.Equal(metricsSupport, ContainsMember(DiagnosticSourceAssembly, "System.Diagnostics.Metrics", "MeterListener", "NotifyMeasurement"));

        RunResult result = await RunForPublishWithWebServer(new BlazorRunOptions(Config));
        Assert.Contains(result.ConsoleOutput, message => message.Contains($"Managed listener received event: {eventSourceSupport}", StringComparison.Ordinal));
        Assert.Contains(result.ConsoleOutput, message => message.Contains($"Managed listener received measurement: {(metricsSupport ? 7 : 0)}", StringComparison.Ordinal));

        bool ContainsMember(string assemblyName, string ns, string typeName, string? methodName = null)
        {
            string assemblyPath = Path.Combine(_projectDir, "obj", Config.ToString(),
                DefaultTargetFrameworkForBlazor, "linked", assemblyName);
            using var reader = new PEReader(File.OpenRead(assemblyPath));
            MetadataReader metadata = reader.GetMetadataReader();
            return metadata.TypeDefinitions.Any(handle =>
            {
                TypeDefinition type = metadata.GetTypeDefinition(handle);
                return metadata.StringComparer.Equals(type.Namespace, ns) &&
                    metadata.StringComparer.Equals(type.Name, typeName) &&
                    (methodName is null || type.GetMethods().Any(method =>
                        metadata.StringComparer.Equals(metadata.GetMethodDefinition(method).Name, methodName)));
            });
        }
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
    [InlineData(Configuration.Debug, false)]
    [InlineData(Configuration.Release, false)]
    public async Task BlazorEventPipeTestWithInterpPgo(Configuration config, bool aot)
    {
        // Interpreter block-count PGO: instrumentation is armed from startup by DOTNET_InterpPGO, the
        // counters are collected into an EventPipe trace while the app runs, and dotnet-pgo turns that
        // trace into an .mibc. R2R is forced off until https://github.com/dotnet/runtime/issues/130521.
        string extraProperties = @"
                <EnableDiagnostics>true</EnableDiagnostics>
                <WasmDebugLevel>0</WasmDebugLevel>
                <PublishReadyToRun>false</PublishReadyToRun>
                <WBTDevServer>true</WBTDevServer>
            ";
        string extraItems = @"<WasmEnvironmentVariable Include=""DOTNET_InterpPGO"" Value=""1"" />";

        ProjectInfo info = CopyTestAsset(config, aot, TestAsset.BlazorBasicTestApp, "blazor_interp_pgo", extraProperties: extraProperties, extraItems: extraItems);

        UpdateCounterPage();

        BuildProject(info, config, new BuildOptions(AssertAppBundle: false));

        async Task CollectInterpPgoTest(IPage page)
        {
            await SetupCounterPage(page, "pgo.nettrace", "collectPgoTrace");
            await ClickAndCollect(page);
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

    private void ValidateInterpPgoTrace(ProjectInfo info, Configuration config, string traceFileName, string expectedMethod)
    {
        string tracePath = Path.GetFullPath(Path.Combine(info.LogPath, traceFileName));
        Assert.True(File.Exists(tracePath), $"PGO trace {tracePath} was not created");

        // The untrimmed IL assemblies next to the app (bin/<Config>/<TFM>) share the MVID of the served
        // webcil, so dotnet-pgo can resolve the block-count events against them.
        string referenceDir = Path.Combine(_projectDir, "bin", config.ToString(), DefaultTargetFrameworkForBlazor);
        Assert.True(Directory.Exists(referenceDir), $"Reference assembly directory {referenceDir} was not found");

        // dotnet-pgo is deployed next to the test by the _AddDotnetPgoToTestPayload target.
        string pgoTool = Path.Combine(AppContext.BaseDirectory, "dotnet-pgo", "dotnet-pgo.dll");
        Assert.True(File.Exists(pgoTool), $"dotnet-pgo was not found at {pgoTool}");

        string mibcPath = Path.Combine(info.LogPath, "pgo.mibc");

        using (var createCmd = new DotNetCommand(s_buildEnv, _testOutput, useDefaultArgs: false).WithWorkingDirectory(_projectDir))
        {
            createCmd.ExecuteWithCapturedOutput(
                $"exec \"{pgoTool}\" create-mibc --trace \"{tracePath}\" --reference \"{Path.Combine(referenceDir, "*.dll")}\" --output \"{mibcPath}\"")
                .EnsureSuccessful();
        }
        Assert.True(File.Exists(mibcPath), $"dotnet-pgo did not produce {mibcPath}");

        string dumpPath = Path.Combine(info.LogPath, "pgo.dump.txt");
        using (var dumpCmd = new DotNetCommand(s_buildEnv, _testOutput, useDefaultArgs: false).WithWorkingDirectory(_projectDir))
        {
            dumpCmd.ExecuteWithCapturedOutput($"exec \"{pgoTool}\" dump --input \"{mibcPath}\" --output \"{dumpPath}\"").EnsureSuccessful();
        }
        string dumpText = File.ReadAllText(dumpPath);
        Assert.Contains(expectedMethod, dumpText);
        // The method list alone can be populated by Jit method-start events; require actual block-count
        // instrumentation so the test fails if no INTOP_PGO_COUNT probe ran or the counters weren't flushed.
        Assert.Contains("BasicBlockIntCount", dumpText);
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

    private async Task ClickAndCollect(IPage page, string? downloadPath = null)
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
            for (int i = 0; i < 5; i++)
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
