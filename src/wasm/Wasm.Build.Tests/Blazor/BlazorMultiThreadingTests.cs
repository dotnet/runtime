// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Playwright;
using Xunit;
using Xunit.Abstractions;

#nullable enable

namespace Wasm.Build.Tests.Blazor;

// Probes Blazor WebAssembly interop on the CoreCLR multi-threaded runtime (P1: managed code on the main managed pthread).
public class BlazorMultiThreadingTests : BlazorWasmTestBase
{
    private const string BlazorPackageVersion = "12.0.0-alpha.1.26575.102";

    public BlazorMultiThreadingTests(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
        : base(output, buildContext)
    {
    }

    [Fact]
    public async Task ProbeInteropModes()
    {
        Configuration config = Configuration.Release;
        bool singleThreaded = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MTPROBE_SINGLE_THREADED"));
        ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.BlazorBasicTestApp, "blazor_mt_probe",
            extraProperties: (singleThreaded ? "" : "<WasmEnableThreads>true</WasmEnableThreads>") + "<NoWarn>$(NoWarn);BL0016</NoWarn>");
        string projectDir = Path.GetDirectoryName(info.ProjectFilePath)!;
        string assemblyName = info.ProjectName;

        foreach (string csproj in Directory.GetFiles(Path.GetDirectoryName(projectDir)!, "*.csproj", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(csproj);
            File.WriteAllText(csproj, text.Replace("11.0.0-preview.4.26211.102", BlazorPackageVersion));
        }

        // Swaps in locally built Blazor assemblies (';'-separated paths) to try aspnetcore fixes.
        string? patchedBlazor = Environment.GetEnvironmentVariable("MTPROBE_PATCHED_BLAZOR");
        if (!string.IsNullOrEmpty(patchedBlazor))
        {
            var swaps = new System.Text.StringBuilder();
            foreach (string dll in patchedBlazor.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                swaps.Append($"""
                        <_MtProbeOriginal Include="@(RuntimeCopyLocalItems)" Condition="'%(Filename)%(Extension)' == '{Path.GetFileName(dll)}'" />
                        <RuntimeCopyLocalItems Remove="@(_MtProbeOriginal)" />
                        <RuntimeCopyLocalItems Include="@(_MtProbeOriginal->'{dll}')" />
                        <_MtProbeSwapped Include="@(_MtProbeOriginal)" />
                        <_MtProbeOriginal Remove="@(_MtProbeOriginal)" />

                    """);
            }
            string text = File.ReadAllText(info.ProjectFilePath);
            File.WriteAllText(info.ProjectFilePath, text.Replace("</Project>", $"""
                  <Target Name="MtProbeSwapBlazor" AfterTargets="ResolvePackageAssets">
                    <ItemGroup>
                {swaps}
                    </ItemGroup>
                    <Message Importance="high" Text="MTPROBE swapped @(_MtProbeSwapped) -> {patchedBlazor}" />
                  </Target>
                </Project>
                """));
        }

        File.WriteAllText(Path.Combine(projectDir, "wwwroot", assemblyName + ".lib.module.js"), """
            export function onRuntimeConfigLoaded(config) {
                const query = new URLSearchParams(globalThis.location.search);
                const mode = query.get("jsThreadBlockingMode");
                if (mode) {
                    config.jsThreadBlockingMode = mode;
                }
                if (query.get("oop") === "true") {
                    config.environmentVariables ??= {};
                    config.environmentVariables["__BLAZOR_WEBASSEMBLY_OUT_OF_PROCESS_RENDERER"] = "true";
                }
                console.log(`MTPROBE config mode=${config.jsThreadBlockingMode} oop=${query.get("oop")} isolated=${globalThis.crossOriginIsolated}`);
            }
            export function onRuntimeReady({ runtimeBuildInfo }) {
                console.log(`MTPROBE WasmEnableThreads=${runtimeBuildInfo.wasmEnableThreads}`);
            }
            globalThis.mtProbe = {
                sync: () => "inproc-ok",
                delayed: () => new Promise(resolve => setTimeout(() => resolve("async-ok"), 10)),
            };
            """);

        File.WriteAllText(Path.Combine(projectDir, "Pages", "MtProbe.razor"), """
            @page "/mtprobe"
            @using System.Threading
            @inject IJSRuntime JS

            <h1>MT probe</h1>
            <p id="probe-status">@status</p>
            <button id="probe-inproc" @onclick="InProc">inproc</button>
            <button id="probe-async" @onclick="AsyncJs">async</button>
            <button id="probe-timer" @onclick="StartTimer">timer</button>
            <button id="probe-wait" @onclick="WaitJs">wait</button>
            <button id="probe-tp-async" @onclick="ThreadPoolAsync">tp-async</button>
            <button id="probe-tp-inproc" @onclick="ThreadPoolInProc">tp-inproc</button>

            @code {
                private string status = "ready";
                private Timer? timer;

                protected override void OnInitialized()
                {
                    Console.WriteLine($"MTPROBE init tid={Environment.CurrentManagedThreadId} isBackground={Thread.CurrentThread.IsBackground} ctx={SynchronizationContext.Current?.GetType().Name}");
                }

                [JSInvokable]
                public static string SyncPing(string s) => $"pong:{s}:tid={Environment.CurrentManagedThreadId}";

                private void InProc()
                {
                    var r = ((IJSInProcessRuntime)JS).Invoke<string>("mtProbe.sync");
                    status = $"inproc:{r}:tid={Environment.CurrentManagedThreadId}";
                }

                private async Task AsyncJs()
                {
                    var r = await JS.InvokeAsync<string>("mtProbe.delayed");
                    status = $"async:{r}:tid={Environment.CurrentManagedThreadId}";
                }

                private void StartTimer()
                {
                    timer = new Timer(_ =>
                    {
                        try
                        {
                            status = $"timer:tid={Environment.CurrentManagedThreadId}";
                            StateHasChanged();
                        }
                        catch (Exception ex)
                        {
                            status = $"timer-ex:{ex.GetType().Name}:tid={Environment.CurrentManagedThreadId}";
                            _ = InvokeAsync(StateHasChanged);
                        }
                    }, null, 10, Timeout.Infinite);
                }

                private async Task ThreadPoolAsync()
                {
                    try
                    {
                        var r = await Task.Run(async () => $"{await JS.InvokeAsync<string>("mtProbe.delayed")}:tid={Environment.CurrentManagedThreadId}");
                        status = $"tp-async:{r}";
                    }
                    catch (Exception ex)
                    {
                        status = $"tp-async-ex:{ex.GetType().Name}:{ex.Message}";
                    }
                }

                private async Task ThreadPoolInProc()
                {
                    try
                    {
                        var r = await Task.Run(() => $"{((IJSInProcessRuntime)JS).Invoke<string>("mtProbe.sync")}:tid={Environment.CurrentManagedThreadId}");
                        status = $"tp-inproc:{r}";
                    }
                    catch (Exception ex)
                    {
                        status = $"tp-inproc-ex:{ex.GetType().Name}:{ex.Message}";
                    }
                }

                private void WaitJs()
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        bool ok = JS.InvokeAsync<string>("mtProbe.delayed").AsTask().Wait(3000);
                        status = $"wait:{(ok ? "completed" : "timeout")}:{sw.ElapsedMilliseconds}ms";
                    }
                    catch (Exception ex)
                    {
                        status = $"wait-ex:{ex.GetType().Name}:{ex.Message}";
                    }
                }
            }
            """);

        BlazorPublish(info, config, new PublishOptions(RuntimeType: singleThreaded ? RuntimeVariant.SingleThreaded : RuntimeVariant.MultiThreaded, AssertAppBundle: false));

        // Overwrites the published (fingerprinted) blazor.webassembly.js with a locally built Web.JS bundle.
        string? patchedBlazorJs = Environment.GetEnvironmentVariable("MTPROBE_PATCHED_BLAZOR_JS");
        if (!string.IsNullOrEmpty(patchedBlazorJs))
        {
            string frameworkDir = GetBlazorBinFrameworkDir(config, forPublish: true);
            foreach (string file in Directory.GetFiles(frameworkDir, "blazor.webassembly*"))
            {
                if (file.EndsWith(".js", StringComparison.Ordinal))
                {
                    File.Copy(patchedBlazorJs, file, overwrite: true);
                    _testOutput.WriteLine($"MTPROBE swapped {file} -> {patchedBlazorJs}");
                }
                else if (file.EndsWith(".gz", StringComparison.Ordinal) || file.EndsWith(".br", StringComparison.Ordinal))
                {
                    File.Delete(file);
                }
            }
        }

        var runs = singleThreaded
            ? new (string name, NameValueCollection query)[]
            {
                (string.IsNullOrEmpty(patchedBlazor) ? "st" : "st-patched", new NameValueCollection()),
            }
            : string.IsNullOrEmpty(patchedBlazor)
            ? new (string name, NameValueCollection query)[]
            {
                ("default-oop", new NameValueCollection { { "oop", "true" } }),
                ("warn-oop", new NameValueCollection { { "jsThreadBlockingMode", "WarnWhenBlockingWait" }, { "oop", "true" } }),
                ("allow-oop", new NameValueCollection { { "jsThreadBlockingMode", "DangerousAllowBlockingWait" }, { "oop", "true" } }),
            }
            : new (string name, NameValueCollection query)[]
            {
                ("patched-default", new NameValueCollection()),
                ("patched-warn", new NameValueCollection { { "jsThreadBlockingMode", "WarnWhenBlockingWait" } }),
            };

        var summary = new List<string>();
        foreach (var (name, query) in runs)
        {
            var results = new List<string>();
            var errors = new List<string>();
            try
            {
                await RunForPublishWithWebServer(new BlazorRunOptions(
                    config,
                    ExtraArgs: "--web-server-use-cors --web-server-use-cop",
                    BrowserQueryString: query,
                    CheckCounter: false,
                    TimeoutSeconds: 30,
                    OnConsoleMessage: (type, message) =>
                    {
                        if (message.StartsWith("MTPROBE", StringComparison.Ordinal))
                            results.Add(message);
                        if (type == "error")
                            errors.Add(message);
                    },
                    OnErrorMessage: message => errors.Add(message),
                    Test: page => Probe(page, assemblyName, results)));
            }
            catch (Exception ex)
            {
                results.Add($"RUN FAILED {ex.GetType().Name}: {FirstLine(ex.Message)}");
            }

            summary.Add($"=== {name}");
            summary.AddRange(results);
            foreach (string error in errors)
                summary.Add($"  console error: {FirstLine(error)}");
        }

        foreach (string line in summary)
            _testOutput.WriteLine(line);
        File.WriteAllLines(Path.Combine(_logPath, "mtprobe-summary.txt"), summary);
    }

    private static async Task Probe(IPage page, string assemblyName, List<string> results)
    {
        const int Timeout = 10_000;

        bool wedged = false;
        async Task Step(string name, Func<Task<string>> action)
        {
            if (wedged)
            {
                results.Add($"MTPROBE {name}: SKIPPED (page wedged)");
                return;
            }
            var sw = Stopwatch.StartNew();
            try
            {
                string value = await action().WaitAsync(TimeSpan.FromSeconds(15));
                results.Add($"MTPROBE {name}: {value} ({sw.ElapsedMilliseconds} ms)");
            }
            catch (TimeoutException)
            {
                wedged = true;
                results.Add($"MTPROBE {name}: HUNG > 15 s");
            }
            catch (Exception ex)
            {
                results.Add($"MTPROBE {name}: FAILED {ex.GetType().Name}: {FirstLine(ex.Message)} ({sw.ElapsedMilliseconds} ms)");
            }
        }

        async Task<string> ClickAndRead(string button, string prefix)
        {
            await page.Locator($"#{button}").ClickAsync(new() { Timeout = Timeout });
            await page.WaitForFunctionAsync(
                "prefix => document.querySelector('#probe-status')?.textContent?.startsWith(prefix)",
                prefix, new() { Timeout = Timeout });
            return await page.Locator("#probe-status").InnerTextAsync(new() { Timeout = Timeout });
        }

        await Step("sync invokeMethod", () => page.EvaluateAsync<string>(
            $"() => {{ try {{ return DotNet.invokeMethod('{assemblyName}', 'SyncPing', 'x'); }} catch (e) {{ return 'threw: ' + e.message; }} }}"));
        await Step("async invokeMethodAsync", () => page.EvaluateAsync<string>(
            $"async () => {{ try {{ return await DotNet.invokeMethodAsync('{assemblyName}', 'SyncPing', 'y'); }} catch (e) {{ return 'threw: ' + e.message; }} }}"));
        await Step("navigate", async () =>
        {
            await page.EvaluateAsync("() => Blazor.navigateTo('/mtprobe')");
            await page.Locator("#probe-status").WaitForAsync(new() { Timeout = Timeout });
            return await page.Locator("#probe-status").InnerTextAsync(new() { Timeout = Timeout });
        });
        await Step("IJSInProcessRuntime.Invoke", () => ClickAndRead("probe-inproc", "inproc"));
        await Step("InvokeAsync", () => ClickAndRead("probe-async", "async"));
        await Step("Timer StateHasChanged", () => ClickAndRead("probe-timer", "timer"));
        await Step("Wait on InvokeAsync", async () =>
        {
            var sw = Stopwatch.StartNew();
            await page.Locator("#probe-wait").ClickAsync(new() { Timeout = Timeout });
            long clickMs = sw.ElapsedMilliseconds;
            await page.WaitForFunctionAsync(
                "() => document.querySelector('#probe-status')?.textContent?.startsWith('wait')",
                null, new() { Timeout = Timeout });
            string status = await page.Locator("#probe-status").InnerTextAsync(new() { Timeout = Timeout });
            return $"{status} click-returned-after={clickMs}ms";
        });
        await Step("Task.Run InvokeAsync", () => ClickAndRead("probe-tp-async", "tp-async"));
        await Step("Task.Run IJSInProcessRuntime.Invoke", () => ClickAndRead("probe-tp-inproc", "tp-inproc"));
        await Step("counter", async () =>
        {
            await page.EvaluateAsync("() => Blazor.navigateTo('/counter')");
            var status = page.Locator("p[role='status']");
            await status.WaitForAsync(new() { Timeout = Timeout });
            await page.Locator("text=\"Click me\"").ClickAsync(new() { Timeout = Timeout });
            await page.WaitForFunctionAsync(
                "() => document.querySelector(\"p[role='status']\")?.textContent?.trim() === 'Current count: 1'",
                null, new() { Timeout = Timeout });
            return await status.InnerTextAsync(new() { Timeout = Timeout });
        });

        if (!wedged)
            await page.EvaluateAsync("() => console.log('WASM EXIT 0')");
    }

    private static string FirstLine(string text)
    {
        int index = text.IndexOfAny(['\r', '\n']);
        return index < 0 ? text : text.Substring(0, index);
    }
}
