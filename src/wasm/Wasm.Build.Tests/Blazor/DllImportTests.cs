// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.NET.Sdk.WebAssembly;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;
using Microsoft.Playwright;

#nullable enable

namespace Wasm.Build.Tests.Blazor;

[TestCategory("native")]
public class DllImportTests : BlazorWasmTestBase
{
    public DllImportTests(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
        : base(output, buildContext)
    {
        _enablePerTestCleanup = true;
    }

    public static TheoryData<Configuration, bool, bool, bool> DllImportTheoryData()
    {
        var data = new TheoryData<Configuration, bool, bool, bool>();
        data.Add(Configuration.Debug, /*build*/true, /*publish*/false, /*metadataUpdater*/false);
        data.Add(Configuration.Release, /*build*/true, /*publish*/false, /*metadataUpdater*/false);
        data.Add(Configuration.Release, /*build*/false, /*publish*/true, /*metadataUpdater*/false);
        data.Add(Configuration.Release, /*build*/false, /*publish*/true, /*metadataUpdater*/true);
        data.Add(Configuration.Release, /*build*/true, /*publish*/true, /*metadataUpdater*/false);
        return data;
    }

    [Theory]
    [MemberData(nameof(DllImportTheoryData))]
    public async Task WithDllImportInMainAssembly(Configuration config, bool build, bool publish, bool metadataUpdater)
    {
        // Based on https://github.com/dotnet/runtime/issues/59255
        string prefix = $"blz_dllimp_{config}_{s_unicodeChars}";
        if (build && publish)
            prefix += "build_then_publish";
        else if (build)
            prefix += "build";
        else
            prefix += "publish";
        if (metadataUpdater)
            prefix += "_hotreload";
        // The implicit relink keeps Hot Reload, so it must not be rejected as the Production prelink.
        bool checkDevelopmentRelink = publish && !build && !metadataUpdater;
        string extraItems = @"<NativeFileReference Include=""mylib.cpp"" />";
        string extraProperties = checkDevelopmentRelink ? """
                <WasmNativeFlavor>Development</WasmNativeFlavor>
                <WasmTestSupport>false</WasmTestSupport>
                """ : metadataUpdater ? """
                <MetadataUpdaterSupport>true</MetadataUpdaterSupport>
                <EnableDiagnostics>false</EnableDiagnostics>
                """ : "";
        ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.BlazorBasicTestApp, prefix, extraItems: extraItems,
            extraProperties: extraProperties);
        File.Copy(Path.Combine(BuildEnvironment.TestAssetsPath, "EntryPoints", "MyDllImport.cs"), Path.Combine(_projectDir, "Pages", "MyDllImport.cs"));
        File.Copy(Path.Combine(BuildEnvironment.TestAssetsPath, "native-libs", "mylib.cpp"), Path.Combine(_projectDir, "mylib.cpp"));
        UpdateFile(Path.Combine("Pages", "MyDllImport.cs"), new Dictionary<string, string> { { "##NAMESPACE##", info.ProjectName } });

        BlazorAddRazorButton("cpp_add", """
            var result = MyDllImports.cpp_add(10, 12);
            outputText = $"{result}";
        """);

        if (build)
            BlazorBuild(info, config, isNativeBuild: true);

        if (publish)
        {
            (_, string output) = BlazorPublish(info, config,
                new PublishOptions(UseCache: false, EnableDiagnostics: checkDevelopmentRelink ? true : null), isNativeBuild: true);
            Assert.Contains("Linking browser WASM", output);
            string linkResponseFile = Path.Combine(GetBuildPaths(config, forPublish: true).ObjDir, "wasm", "for-publish", "emcc-link.rsp");
            string eventPipeArchive = Assert.Single(File.ReadLines(linkResponseFile)
                .Select(line => Path.GetFileName(line.Trim('"')))
                .Where(name => name.StartsWith("libeventpipe-", System.StringComparison.Ordinal)));
            Assert.Equal(checkDevelopmentRelink ? "libeventpipe-enabled.a" : "libeventpipe-disabled.a", eventPipeArchive);
            if (checkDevelopmentRelink)
            {
                string frameworkDir = GetBlazorBinFrameworkDir(config, forPublish: true);
                var bootConfig = _provider.GetBootJson(_provider.GetBootConfigPath(frameworkDir));
                var diagnosticsModule = Assert.Single(Assert.IsType<AssetsData>(bootConfig.resources).jsModuleDiagnostics);
                Assert.True(File.Exists(Path.Combine(frameworkDir, diagnosticsModule.name)));
            }
        }

        BlazorRunOptions runOptions = new(config, Test: TestDllImport);
        if (publish)
            await RunForPublishWithWebServer(runOptions);
        else
            await RunForBuildWithDotnetRun(runOptions);

        async Task TestDllImport(IPage page)
        {
            await page.Locator("text=\"cpp_add\"").ClickAsync();
            var txt = await page.Locator("p[role='test']").InnerHTMLAsync();
            Assert.Equal("Output: 22", txt);
        }
    }

    private void BlazorAddRazorButton(string buttonText, string customCode, string methodName = "test") =>
        UpdateFile(Path.Combine("Pages", "Counter.razor"), new Dictionary<string, string> {
                {
                    @"<button class=""btn btn-primary"" @onclick=""IncrementCount"">Click me</button>",
                    $@"
                        <button class=""btn btn-primary"" @onclick=""IncrementCount"">Click me</button>
                        <p role=""{methodName}"">Output: @outputText</p>
                        <button class=""btn btn-primary"" @onclick=""{methodName}"">{buttonText}</button>
                    "
                },
                {
                    "private int currentCount = 0;",
                    $@"
                        private int currentCount = 0;
                        private string outputText = string.Empty;
                        public void {methodName}()
                        {{
                            {customCode}
                        }}
                    "
                }
            });
}
