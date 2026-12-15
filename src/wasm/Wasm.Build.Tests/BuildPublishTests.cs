// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;
using System.Collections.Generic;

#nullable enable

namespace Wasm.Build.Tests
{
    public class BuildPublishTests : WasmTemplateTestsBase
    {
        public BuildPublishTests(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
            : base(output, buildContext)
        {
        }

        [Fact]
        [TestCategory("no-workload")]
        public Task SharedMemoryIsAppOwnedAndOptIn() => SharedMemoryIsAppOwnedAndOptInCore(nativeRelink: false);

        [Fact]
        [TestCategory("native"), TestCategory("workload")]
        public Task SharedMemoryIsAppOwnedAndOptInNativeRelink() => SharedMemoryIsAppOwnedAndOptInCore(nativeRelink: true);

        private async Task SharedMemoryIsAppOwnedAndOptInCore(bool nativeRelink)
        {
            const Configuration Config = Configuration.Debug;
            ProjectInfo info = CreateWasmTemplateProject(Template.WasmBrowser, Config, "shared_opt_in", addFrameworkArg: true,
                extraProperties: "<PublishReadyToRun>true</PublishReadyToRun><WasmFingerprintAssets>true</WasmFingerprintAssets>",
                extraItems: IsUsingWorkloads ? "" : $"""
                    <PackageReference Include="Microsoft.NET.Runtime.WebAssembly.Sdk"
                                      Version="{s_buildEnv.GetRuntimePackVersion(DefaultTargetFramework)}"
                                      GeneratePathProperty="true" PrivateAssets="all" />
                    """,
                insertAtEnd: IsUsingWorkloads ? "" : """
                    <Import Project="$(PkgMicrosoft_NET_Runtime_WebAssembly_Sdk)\Sdk\Sdk.targets"
                            Condition="'$(WasmBuildNative)' == 'true' and '$(PkgMicrosoft_NET_Runtime_WebAssembly_Sdk)' != ''" />
                    """);
            UpdateFile("Program.cs", """
                using System.Runtime.InteropServices.JavaScript;
                using System.Text;
                using System.Threading.Tasks;

                internal static partial class Program
                {
                    public static int Main() => 0;
                    [JSImport("increment", "test")]
                    internal static partial int Import(int value);
                    [JSImport("delayed", "test")]
                    internal static partial Task<int> Delayed(int value);
                    [JSExport]
                    internal static int Increment(int value) => value + 1;
                    [JSExport]
                    internal static int ThroughImport(int value) => Import(value);
                    [JSExport]
                    internal static Task<int> ThroughAsyncImport(int value) => Delayed(value);
                    [JSImport("INTERNAL.getAppSettingsBytes")]
                    [return: JSMarshalAs<JSType.Array<JSType.Number>>]
                    internal static partial byte[] ReadSettings(string fileName);
                    [JSExport]
                    internal static string ReadAppSettings() => Encoding.UTF8.GetString(ReadSettings("appsettings.json"));
                }
                """);
            File.WriteAllText(Path.Combine(_projectDir, "wwwroot", "appsettings.json"), """{"source":"file"}""");
            File.WriteAllText(Path.Combine(_projectDir, "wwwroot", "application-worker.js"), """
                const { dotnet } = await import(new URL(location.href).searchParams.get("loader"));
                self.postMessage(typeof dotnet.create);
                """);
            UpdateFile(Path.Combine("wwwroot", "main.js"), $$"""
                import { dotnet, exit } from "./_framework/dotnet.js";
                const shared = new URLSearchParams(location.search).get("shared") === "true";
                const check = (value, message) => { if (!value) throw new Error(message); };
                const appWorkerUrl = new URL(import.meta.resolve("./application-worker.js"));
                appWorkerUrl.searchParams.set("loader", import.meta.resolve("./_framework/dotnet.js"));
                const appWorker = new Worker(appWorkerUrl, { type: "module" });
                let workerTimeout;
                try {
                    const message = await new Promise((resolve, reject) => {
                        appWorker.onmessage = event => resolve(event.data);
                        appWorker.onerror = reject;
                        workerTimeout = setTimeout(() => reject(new Error("The loader did not finish in an application-owned worker")), 30000);
                    });
                    check(message === "function", "The loader did not expose a builder in an application-owned worker");
                } finally {
                    clearTimeout(workerTimeout);
                    appWorker.terminate();
                }
                const builder = dotnet.withConfig({ logExitCode: true, exitOnUnhandledError: true });
                const settingsText = '{"source":"provider","value":42}';
                const checkSettings = () => {
                    const internal = getDotnetRuntime(0).INTERNAL;
                    check(internal.getAppSettingsFiles().includes("appsettings.json"), "UI settings list is missing");
                    check(new TextDecoder().decode(internal.getAppSettingsBytes("appsettings.json")) === settingsText, "UI settings bytes changed");
                };
                let configCalls = 0;
                builder.withConfigLoaded(config => {
                    configCalls++;
                    check(!!config.runInWorker === shared, "Embedded boot flag does not match the build property");
                    const asset = config.resources.appsettings.find(asset => asset.virtualPath === "appsettings.json");
                    check(asset, "Appsettings boot asset is missing");
                    asset.buffer = Promise.resolve(new TextEncoder().encode(settingsText).buffer);
                    asset.loadIntoVfs = false;
                });
                builder.withDotnetReady(checkSettings);
                await builder.download({{nativeRelink.ToString().ToLowerInvariant()}});
                if (!{{nativeRelink.ToString().ToLowerInvariant()}}) checkSettings();
                const runtime = await builder.create();
                check(configCalls === 1, "Preload/create initialized config more than once");
                check(!!runtime.getConfig().runInWorker === shared, "Boot config does not match WasmRunInWorker");
                check(typeof builder.withWorker === "undefined", "Removed worker builder API is still exposed");
                check(crossOriginIsolated === shared, "Unexpected isolation mode");
                const config = runtime.getConfig();
                for (const asset of [config.resources.wasmNative[0], config.resources.coreAssembly[0]]) {
                    const url = asset.resolvedUrl ?? new URL("_framework/" + asset.name, document.baseURI).href;
                    const response = await fetch(url);
                    check(response.ok, "Asset fetch failed");
                    const bytes = await response.arrayBuffer();
                    const digest = new Uint8Array(await crypto.subtle.digest("SHA-256", bytes));
                    const hash = "sha256-" + btoa(String.fromCharCode(...digest));
                    check(hash === asset.hash, "Integrity does not describe deployed bytes");
                }
                runtime.setModuleImports("test", {
                    increment: value => value + 1,
                    delayed: async value => value + 1
                });
                const exports = (await runtime.getAssemblyExports("{{info.ProjectName}}")).Program;
                check(exports.ReadAppSettings() === settingsText, "Native-host settings bytes changed");
                check(exports.Increment(41) === 42, "Scalar export failed");
                check(exports.ThroughImport(41) === 42, "Scalar import failed");
                const results = await Promise.all(Array.from({ length: 70 }, (_, value) => exports.ThroughAsyncImport(value)));
                check(results.every((value, index) => value === index + 1), "Async import failed");
                if (shared) {
                    check(runtime.INTERNAL.workerMemoryViews.getViews().u8.buffer instanceof SharedArrayBuffer, "Memory is not shared");
                } else {
                    check(runtime.localHeapViewU8().buffer instanceof ArrayBuffer, "Ordinary memory is shared");
                }
                if (shared) {
                    const running = runtime.runMain();
                    await runtime.runMainAndExit().then(
                        () => { throw new Error("Concurrent exit unexpectedly succeeded"); },
                        error => check(error.message.includes("another command"), "Wrong concurrent command error"));
                    check(await running === 0, "Rejected concurrent exit interrupted Main");
                    check(exports.Increment(41) === 42, "Rejected concurrent exit terminated the runtime");
                }
                console.log("TestOutput -> Opt-in scalar worker interop passed");
                const code = await runtime.runMainAndExit();
                exit(code);
                """);

            var provider = new WasmSdkBasedProjectProvider(_testOutput, DefaultTargetFramework);
            foreach (bool shared in new[] { true, false, true })
            {
                string workerArg = shared ? "-p:WasmRunInWorker=true " : "";
                string args = $"{workerArg}-p:WasmBuildNative={nativeRelink.ToString().ToLowerInvariant()} -p:UsingBrowserRuntimeWorkload={IsUsingWorkloads.ToString().ToLowerInvariant()}";
                BuildProject(info, Config, new BuildOptions(UseCache: false,
                    ExtraMSBuildArgs: args + " -p:WasmBuildOnlyAfterPublish=false"), isNativeBuild: nativeRelink);
                string buildBootPath = provider.GetBootConfigPath(GetBinFrameworkDir(Config, forPublish: false));
                Assert.Equal(shared, provider.GetBootJson(buildBootPath).runInWorker == true);
                PublishProject(info, Config, new PublishOptions(UseCache: false, ExtraMSBuildArgs: args), isNativeBuild: nativeRelink);
                RunResult result = await RunForPublishWithWebServer(new BrowserRunOptions(Config,
                    BrowserQueryString: new System.Collections.Specialized.NameValueCollection { ["shared"] = shared ? "true" : "false" },
                    ExtraArgs: shared ? "--web-server-use-cop" : ""));
                Assert.Contains("Opt-in scalar worker interop passed", result.TestOutput);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        [TestCategory("no-workload")]
        public void NoBuildPublishRejectsWorkerModeChange(bool buildInWorker)
        {
            const Configuration Config = Configuration.Debug;
            ProjectInfo info = CreateWasmTemplateProject(Template.WasmBrowser, Config, "worker_publish_no_build", addFrameworkArg: true);
            string buildMode = buildInWorker ? "true" : "false";
            string publishMode = buildInWorker ? "false" : "true";
            BuildProject(info, Config, new BuildOptions(ExtraMSBuildArgs: $"-p:WasmBuildNative=false -p:WasmRunInWorker={buildMode}"), isNativeBuild: false);
            (_, string output) = PublishProject(info, Config, new PublishOptions(UseCache: false, ExpectSuccess: false,
                ExtraMSBuildArgs: $"--no-build -p:WasmBuildNative=false -p:WasmRunInWorker={publishMode}"), isNativeBuild: false);
            Assert.Contains("WasmRunInWorker differs from the preceding build. Publish without --no-build", output);
            string sameMode = buildInWorker ? " -p:WasmRunInWorker=true" : "";
            PublishProject(info, Config, new PublishOptions(UseCache: false,
                ExtraMSBuildArgs: $"--no-build -p:WasmBuildNative=false{sameMode}"), isNativeBuild: false);
        }

        [Theory]
        [BuildAndRun(config: Configuration.Release)]
        [BuildAndRun(config: Configuration.Debug)]
        public async Task BuildThenPublishNoAOT(Configuration config, bool aot)
        {
            ProjectInfo info = CopyTestAsset(config, aot, TestAsset.WasmBasicTestApp, "build_publish");
            BuildProject(info, config);

            if (!_buildContext.TryGetBuildFor(info, out BuildResult? result))
                throw new XunitException($"Test bug: could not get the build result in the cache");

            BrowserRunOptions runOptions = new(config, TestScenario: "DotnetRun");
            await RunForBuildWithDotnetRun(runOptions);

            PublishProject(info, config, new PublishOptions(UseCache: false));
            await RunForPublishWithWebServer(runOptions);
        }

        [Theory]
        [BuildAndRun(config: Configuration.Release, aot: true)]
        // TODO-WASM: https://github.com/dotnet/runtime/issues/135046
        [TestCategory("native"), TestCategory("coreclr-excluded")]
        public async Task BuildThenPublishWithAOT(Configuration config, bool aot)
        {
            ProjectInfo info = CopyTestAsset(config, aot, TestAsset.WasmBasicTestApp, "build_publish");
            
            bool isPublish = false;
            (_, string output) = BuildProject(info, config, new BuildOptions(Label: "first_build", AOT: aot), isNativeBuild: aot);
            
            BuildPaths paths = GetBuildPaths(config, forPublish: isPublish);
            // With CopyToOutputDirectory=Never, framework files aren't copied to bin/_framework/
            // during build. They live in obj subdirs: dotnet.native.* in obj/wasm/for-build/
            // (for native rebuilds like Release+AOT), and JS/source maps in obj/{config}/{tfm}/fx/{source-id}/_framework/.
            // The boot config (dotnet.js) is at obj/{config}/{tfm}/dotnet.js.
            string fxFrameworkDir = WasmSdkBasedProjectProvider.GetMaterializedFrameworkDir(paths.ObjDir);

            BuildPaths buildObjPaths = paths with { BinFrameworkDir = fxFrameworkDir };
            IDictionary<string, (string fullPath, bool unchanged)> pathsDict =
                GetFilesTable(info.ProjectName, aot, buildObjPaths, unchanged: false, bootConfigDir: paths.ObjDir);

            // dotnet.native.* are produced by the native rebuild into obj/wasm/for-build/ using
            // their canonical (non-fingerprinted) names — fingerprinting is applied later when
            // publishing to bin.
            foreach (var nativeName in new[] { "dotnet.native.wasm", "dotnet.native.js" })
            {
                if (pathsDict.TryGetValue(nativeName, out var entry))
                {
                    pathsDict[nativeName] = (Path.Combine(paths.ObjWasmDir, nativeName), entry.unchanged);
                }
            }

            // dotnet.runtime.js lives in the materialized fx dir under its canonical (non-fingerprinted)
            // name during build — fingerprinting is applied later when publishing to bin. GetFilesTable
            // rewrites this entry to the fingerprinted name (from the boot config, which already reflects
            // the publish layout), so override it back to the unfingerprinted obj/fx path.
            if (pathsDict.TryGetValue("dotnet.runtime.js", out var runtimeJsEntry))
            {
                pathsDict["dotnet.runtime.js"] = (Path.Combine(fxFrameworkDir, "dotnet.runtime.js"), runtimeJsEntry.unchanged);
            }
            
            string mainDll = $"{info.ProjectName}.dll";
            var firstBuildStat = StatFiles(pathsDict);
            Assert.True(firstBuildStat["pinvoke.o"].Exists);
            Assert.False(firstBuildStat[$"{mainDll}.bc"].Exists);

            CheckOutputForNativeBuild(expectAOT: false, expectRelinking: isPublish || aot, info.ProjectName, output);

            if (!_buildContext.TryGetBuildFor(info, out BuildResult? result))
                throw new XunitException($"Test bug: could not get the build result in the cache");

            BrowserRunOptions runOptions = new(config, TestScenario: "DotnetRun");
            await RunForBuildWithDotnetRun(runOptions);

            File.Move(result!.LogFile, Path.ChangeExtension(result.LogFile!, ".first.binlog"));
    
            _testOutput.WriteLine($"{Environment.NewLine}Publishing with no changes ..{Environment.NewLine}");

            // relink by default for Release+publish
            isPublish = true;
            (_, output) = PublishProject(info, config, new PublishOptions(Label: "first_publish", UseCache: false, AOT: aot));
            
            // publish has different paths ("for-publish", not "for-build")
            paths = GetBuildPaths(config, forPublish: isPublish);
            pathsDict = GetFilesTable(info.ProjectName, aot, paths, unchanged: false);  
            IDictionary<string, FileStat> publishStat = StatFiles(pathsDict);
            Assert.True(publishStat["pinvoke.o"].Exists);
            Assert.True(publishStat[$"{mainDll}.bc"].Exists);
            CheckOutputForNativeBuild(expectAOT: true, expectRelinking: isPublish || aot, info.ProjectName, output);
            
            // source maps are created for build but not for publish, make sure CompareStat won't expect them in publish:
            pathsDict["dotnet.js.map"] = (pathsDict["dotnet.js.map"].fullPath, unchanged: false);
            pathsDict["dotnet.runtime.js.map"] = (pathsDict["dotnet.runtime.js.map"].fullPath, unchanged: false);
            CompareStat(firstBuildStat, publishStat, pathsDict);
            await RunForPublishWithWebServer(runOptions);

            // second build
            isPublish = false;
            (_, output) = BuildProject(info, config, new BuildOptions(Label: "second_build", UseCache: false, AOT: aot), isNativeBuild: aot);
            var secondBuildStat = StatFiles(pathsDict);
            
            // no relinking, or AOT
            CheckOutputForNativeBuild(expectAOT: false, expectRelinking: isPublish || aot, info.ProjectName, output);

            // no native files changed
            pathsDict.UpdateTo(unchanged: true);
            CompareStat(publishStat, secondBuildStat, pathsDict);
        }

        void CheckOutputForNativeBuild(bool expectAOT, bool expectRelinking, string projectName, string buildOutput)
        {
            TestUtils.AssertMatches(@$"{projectName}.dll -> {projectName}.dll.bc", buildOutput, contains: expectAOT);
            TestUtils.AssertMatches(@$"{projectName}.dll.bc -> {projectName}.dll.o", buildOutput, contains: expectAOT);
            TestUtils.AssertMatches("pinvoke.c -> pinvoke.o", buildOutput, contains: expectRelinking || expectAOT);
        }
    }
}
