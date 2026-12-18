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

    [Theory]
    [InlineData(Configuration.Debug, true, false, false)]
    [InlineData(Configuration.Release, true, false, false)]
    [InlineData(Configuration.Release, false, true, false)]
    [InlineData(Configuration.Release, true, true, false)]
    [InlineData(Configuration.Release, false, true, true)]
    public async Task WithDllImportInMainAssembly(Configuration config, bool build, bool publish, bool hotReloadWithoutDiagnostics)
    {
        // Based on https://github.com/dotnet/runtime/issues/59255
        string prefix = $"blz_dllimp_{config}_{s_unicodeChars}";
        if (build && publish)
            prefix += "build_then_publish";
        else if (build)
            prefix += "build";
        else
            prefix += "publish";
        bool checkDevelopmentRelink = publish && !build && !hotReloadWithoutDiagnostics;
        string extraItems = @"<NativeFileReference Include=""mylib.cpp"" />";
        if (hotReloadWithoutDiagnostics)
            extraItems += """<WasmEnvironmentVariable Include="DOTNET_MODIFIABLE_ASSEMBLIES" Value="debug" />""";
        string extraProperties = hotReloadWithoutDiagnostics
            ? """
                <MetadataUpdaterSupport>true</MetadataUpdaterSupport>
                <EnableDiagnostics>false</EnableDiagnostics>
                <WasmBuildNative>true</WasmBuildNative>
                <WasmTestSupport>false</WasmTestSupport>
                """
            : checkDevelopmentRelink ? """
                <WasmNativeFlavor>Development</WasmNativeFlavor>
                <WasmTestSupport>false</WasmTestSupport>
                """ : "";
        ProjectInfo info = CopyTestAsset(config, aot: false, TestAsset.BlazorBasicTestApp, prefix, extraItems: extraItems, extraProperties: extraProperties);
        if (hotReloadWithoutDiagnostics)
        {
            UpdateFile("Program.cs", new Dictionary<string, string>
            {
                ["var builder"] = """
                    if (!System.Reflection.Metadata.MetadataUpdater.IsSupported)
                        throw new System.InvalidOperationException("The relinked runtime does not support Hot Reload.");

                    var builder
                    """
            });
        }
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
                new PublishOptions(UseCache: false, AssertAppBundle: !hotReloadWithoutDiagnostics,
                    EnableDiagnostics: checkDevelopmentRelink ? true : null), isNativeBuild: true);
            Assert.Contains("Linking browser WASM", output);
            string linkResponseFile = Path.Combine(GetBuildPaths(config, forPublish: true).ObjDir, "wasm", "for-publish", "emcc-link.rsp");
            string eventPipeArchive = Assert.Single(File.ReadLines(linkResponseFile)
                .Select(line => Path.GetFileName(line.Trim('"')))
                .Where(name => name.StartsWith("libeventpipe-", System.StringComparison.Ordinal)));
            Assert.Equal(checkDevelopmentRelink ? "libeventpipe-enabled.a" : "libeventpipe-disabled.a", eventPipeArchive);
            if (checkDevelopmentRelink || hotReloadWithoutDiagnostics)
            {
                string frameworkDir = GetBlazorBinFrameworkDir(config, forPublish: true);
                var bootConfig = _provider.GetBootJson(_provider.GetBootConfigPath(frameworkDir));
                var diagnostics = Assert.IsType<AssetsData>(bootConfig.resources).jsModuleDiagnostics;
                if (hotReloadWithoutDiagnostics)
                    Assert.False(diagnostics?.Count > 0);
                else
                    Assert.True(File.Exists(Path.Combine(frameworkDir, Assert.Single(diagnostics).name)));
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
