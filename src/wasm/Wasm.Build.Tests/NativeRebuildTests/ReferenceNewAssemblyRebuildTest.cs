// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.NET.Sdk.WebAssembly;
using Wasm.Build.Tests;
using Xunit;
using Xunit.Abstractions;

#nullable enable

namespace Wasm.Build.NativeRebuild.Tests
{
    // TODO-WASM: https://github.com/dotnet/runtime/issues/135046
    [TestCategory("native"), TestCategory("coreclr-excluded")]
    public class ReferenceNewAssemblyRebuildTest : NativeRebuildTestsBase
    {
        public ReferenceNewAssemblyRebuildTest(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
            : base(output, buildContext)
        {
        }

        [Theory]
        [MemberData(nameof(NativeBuildData))]
        public async Task ReferenceNewAssembly(Configuration config, bool aot, bool nativeRelink, bool invariant)
        {
            ProjectInfo info = CopyTestAsset(config, aot, TestAsset.WasmBasicTestApp, "rebuild_tasks");     
            BuildPaths paths = await FirstNativeBuildAndRun(info, config, aot, nativeRelink, invariant);

            WasmSdkBasedProjectProvider provider = GetProvider<WasmSdkBasedProjectProvider>();
            AssetsData assets = (AssetsData)provider.GetBootJson(provider.GetBootConfigPath(paths.BinFrameworkDir)).resources;
            Assert.DoesNotContain(
                $"System.Text.RegularExpressions{ProjectProviderBase.WasmAssemblyExtension}",
                assets.coreAssembly.Concat(assets.assembly).Select(asset => asset.virtualPath));

            var pathsDict = GetFilesTable(info.ProjectName, aot, paths, unchanged: false);
            pathsDict.UpdateTo(unchanged: true, "corebindings.o");
            pathsDict.UpdateTo(unchanged: true, "driver.o");
            if (!aot) // relinking
                pathsDict.UpdateTo(unchanged: true, "driver-gen.c");

            var originalStat = StatFiles(pathsDict);

            ReplaceFile(Path.Combine("Common", "Program.cs"), Path.Combine(BuildEnvironment.TestAssetsPath, "EntryPoints", "NativeRebuildNewAssembly.cs"));

            Rebuild(info, config, aot, nativeRelink, invariant, assertAppBundle: !aot);
            var newStat = StatFilesAfterRebuild(pathsDict);

            CompareStat(originalStat, newStat, pathsDict);
            await RunForPublishWithWebServer(new BrowserRunOptions(config, ExpectedExitCode: 42, TestScenario: "DotnetRun"));
        }
    }
}
