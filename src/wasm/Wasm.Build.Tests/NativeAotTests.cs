// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

#nullable enable

namespace Wasm.Build.Tests;

// Publishes with PublishAot=true through the WebAssembly SDK, using the ILCompiler and NativeAOT runtime packs
// from the local build, and runs the app in the browser through dotnet.js.
// NativeAOT compiles all managed code into dotnet.native.wasm, so these tests only run in the WebCIL lane.
public class NativeAotTests : WasmTemplateTestsBase
{
    public NativeAotTests(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
        : base(output, buildContext)
    {
        _enablePerTestCleanup = true;
    }

    [ConditionalTheory(typeof(BuildTestBase), nameof(UseWebcil))]
    [InlineData(Configuration.Debug)]
    [InlineData(Configuration.Release)]
    [TestCategory("workload")]
    public async Task BrowserTemplatePublishAndRun(Configuration config)
    {
        ProjectInfo info = CreateWasmTemplateProject(Template.WasmBrowser, config, "naot", extraProperties: "<PublishAot>true</PublishAot>");
        UpdateFile("Program.cs", new Dictionary<string, string>
        {
            // Render once to call into JavaScript and resume after an awaited timer.
            { "while (true)", $"int i = 0;{Environment.NewLine}while (i++ < 1)" },
            { "partial class StopwatchSample", $"Console.WriteLine($\"TestOutput -> IsDynamicCodeSupported: {{System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported}}\");{Environment.NewLine}return 42;{Environment.NewLine}partial class StopwatchSample" },
            { "Hello, Browser!", "TestOutput -> Hello, Browser!" }
        });
        UpdateBrowserMainJs();

        PublishProject(info, config, new PublishOptions(UseCache: false, AssertAppBundle: false));
        AssertNativeAotPublishOutput(config, info.ProjectName);

        RunResult result = await RunForPublishWithWebServer(new BrowserRunOptions(config, ExpectedExitCode: 42));
        Assert.Contains("Hello, Browser!", result.TestOutput);
        Assert.Contains("IsDynamicCodeSupported: False", result.TestOutput);
    }

    private void AssertNativeAotPublishOutput(Configuration config, string projectName)
    {
        string runtimePackVersion = s_buildEnv.GetRuntimePackVersion(DefaultTargetFramework);
        AssertRestoredPackage("microsoft.netcore.app.runtime.nativeaot.browser-wasm");
        AssertRestoredPackage("microsoft.dotnet.ilcompiler");
        AssertRestoredPackage(Path.GetFileName(Assert.Single(Directory.GetDirectories(_nugetPackagesDir, "runtime.*.microsoft.dotnet.ilcompiler"))));

        string frameworkDir = GetBinFrameworkDir(config, forPublish: true);
        Assert.NotEmpty(Directory.EnumerateFiles(frameworkDir, "dotnet.native*.wasm"));
        foreach (string assemblyName in new[] { "System.Private.CoreLib", projectName })
        {
            string[] assemblies = Directory.GetFiles(frameworkDir, $"{assemblyName}.*");
            Assert.True(assemblies.Length == 0, $"Did not expect managed assemblies in {frameworkDir}, but found {string.Join(", ", assemblies)}");
        }

        void AssertRestoredPackage(string package)
        {
            string packageDir = Path.Combine(_nugetPackagesDir, package, runtimePackVersion);
            Assert.True(Directory.Exists(packageDir), $"Expected {package} {runtimePackVersion} from the local build to be restored to {packageDir}");
        }
    }
}
