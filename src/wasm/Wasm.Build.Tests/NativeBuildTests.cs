// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

#nullable enable

namespace Wasm.Build.Tests
{
    public class NativeBuildTests : WasmTemplateTestsBase
    {
        public NativeBuildTests(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
            : base(output, buildContext)
        {
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        [TestCategory("native"), TestCategory("workload")]
        public async Task NativeRelinkWithoutManagedTimers(bool runInWorker)
        {
            Configuration config = Configuration.Release;
            ProjectInfo info = CreateWasmTemplateProject(
                Template.WasmBrowser, config, "native_relink_without_timers",
                extraProperties: $"<WasmBuildNative>true</WasmBuildNative><PublishTrimmed>true</PublishTrimmed><WasmRunInWorker>{runInWorker.ToString().ToLowerInvariant()}</WasmRunInWorker>");
            ReplaceFile("Program.cs", Path.Combine(BuildEnvironment.TestAssetsPath, "EntryPoints", "SimpleSourceChange.cs"));
            ReplaceMainJsWithMinimalRunMain();

            PublishProject(info, config, new PublishOptions(AssertAppBundle: false), isNativeBuild: true);
            await RunForPublishWithWebServer(new BrowserRunOptions(config, ExpectedExitCode: 55,
                ExtraArgs: runInWorker ? "--web-server-use-cop" : ""));
        }

        [Theory]
        [BuildAndRun]
        [TestCategory("wasm-opt")]
        public async Task SimpleNativeBuild(Configuration config, bool aot)
        {
            Assert.False(aot);
            ProjectInfo info = CreateWasmTemplateProject(
                Template.WasmBrowser,
                config,
                "simple_native_build",
                extraProperties: "<WasmBuildNative>true</WasmBuildNative>");
            
            UpdateBrowserProgramFile();
            // The replacement program does not use JS interop, so the JS interop assembly would be
            // linked away by the trimmer (CoreCLR-Wasm) and the template main.js (which calls
            // getAssemblyExports) would fail at startup.
            ReplaceMainJsWithMinimalRunMain();

            (string _, string buildOutput) = PublishProject(info, config, isNativeBuild: true);
            if (EnvironmentVariables.UseWasmOpt)
                Assert.Contains("Running wasm-opt with", buildOutput);
            await RunForPublishWithWebServer(new BrowserRunOptions(config, ExpectedExitCode: 42));
        }

        [Theory]
        [BuildAndRun]
        [TestCategory("native")]
        [SkipOnPlatform(TestPlatforms.AnyUnix, "The cmd.exe quoting behavior this covers is Windows-specific.")]
        public async Task NativeBuildWithSpecialCharsInTempPath(Configuration config, bool aot)
        {
            Assert.False(aot);
            // Regression test for https://github.com/dotnet/runtime/issues/120327.
            // On Windows the compiler (emcc.bat) is launched via `cmd /S /c "chcp 65001 > nul && "<emcc>" ... -o "<tmpObjFile>" "<srcFile>""`,
            // where the temporary object/source paths live under %TEMP%. Windows user profile names can contain
            // parentheses (e.g. "John(US)"), which puts parentheses in %TEMP%. Without `/S`, `cmd /c "<path>"`
            // strips the quotes around that path and mis-parses it at the first '(', failing the native build with
            // "'C:\Users\John' is not recognized as an internal or external command"; `/S` keeps the inner quotes intact.
            // The unicode chars additionally cover the UTF-8 (chcp 65001) handling, which exists so
            // non-ASCII (e.g. GB18030) temp/user paths work.
            ProjectInfo info = CreateWasmTemplateProject(
                Template.WasmBrowser,
                config,
                "parens_temp",
                extraProperties: "<WasmBuildNative>true</WasmBuildNative>");

            UpdateBrowserProgramFile();
            ReplaceMainJsWithMinimalRunMain();

            string tempWithParens = Path.Combine(BuildEnvironment.TmpPath, $"tmp ({GetRandomId()}) {s_unicodeChars}");
            Directory.CreateDirectory(tempWithParens);
            var envVars = new Dictionary<string, string>
            {
                ["TMP"] = tempWithParens,
                ["TEMP"] = tempWithParens,
            };

            PublishProject(info, config, new PublishOptions(ExtraBuildEnvironmentVariables: envVars), isNativeBuild: true);
            await RunForPublishWithWebServer(new BrowserRunOptions(config, ExpectedExitCode: 42));
        }

        [Fact]
        public async Task ZipArchiveInteropTest()
        {
            Configuration config = Configuration.Debug;
            ProjectInfo info = CopyTestAsset(config, false, TestAsset.WasmBasicTestApp, "ZipArchiveInteropTest", extraProperties: "<WasmBuildNative>true</WasmBuildNative>");
            BuildProject(info, config, new BuildOptions(AssertAppBundle: false));
            BuildPaths paths = GetBuildPaths(config, forPublish: false);
            Assert.DoesNotContain("System_Security_Cryptography", File.ReadAllText(Path.Combine(paths.ObjWasmDir, "callhelpers-pinvoke.cpp")));
            RunResult result = await RunForBuildWithDotnetRun(new BrowserRunOptions(config, TestScenario: "ZipArchiveInteropTest"));
            Assert.Collection(
                result.TestOutput,
                m => Assert.Equal("Zip file created successfully.", m)
            );
        }
    }
}
