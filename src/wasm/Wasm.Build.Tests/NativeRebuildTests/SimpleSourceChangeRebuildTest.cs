// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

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
    [TestCategory("native")]
    public class SimpleSourceChangeRebuildTest : NativeRebuildTestsBase
    {
        public SimpleSourceChangeRebuildTest(ITestOutputHelper output, SharedBuildPerTestClassFixture buildContext)
            : base(output, buildContext)
        {
        }

        [Theory]
        [MemberData(nameof(NativeBuildData))]
        public async Task SimpleStringChangeInSource(Configuration config, bool aot, bool nativeRelink, bool invariant)
        {
            ProjectInfo info = CopyTestAsset(config, aot, TestAsset.WasmBasicTestApp, "rebuild_simple");
            BuildPaths paths = await FirstNativeBuildAndRun(info, config, aot, nativeRelink, invariant);

            string mainAssembly = $"{info.ProjectName}{ProjectProviderBase.WasmAssemblyExtension}";
            var pathsDict = GetFilesTable(info.ProjectName, aot, paths, unchanged: true);
            WasmSdkBasedProjectProvider provider = GetProvider<WasmSdkBasedProjectProvider>();
            AssetsData assets = (AssetsData)provider.GetBootJson(provider.GetBootConfigPath(paths.BinFrameworkDir)).resources;
            WebcilAsset? bundle = assets.coreAssembly.SingleOrDefault(asset => asset.isBundle == true);
            string managedAsset = mainAssembly;
            if (bundle is not null)
            {
                pathsDict.Remove(mainAssembly);
                managedAsset = bundle.virtualPath;
                pathsDict.Add(managedAsset, (Path.Combine(paths.BinFrameworkDir, bundle.name), true));
            }
            pathsDict.UpdateTo(unchanged: false, managedAsset);
            bool dotnetNativeFilesUnchanged = !aot;
            pathsDict.UpdateTo(unchanged: dotnetNativeFilesUnchanged, "dotnet.native.wasm", "dotnet.native.js");

            if (aot)
                pathsDict.UpdateTo(unchanged: false, $"{info.ProjectName}.dll.bc", $"{info.ProjectName}.dll.o");

            var originalStat = StatFiles(pathsDict);
            Assert.True(originalStat[managedAsset].Exists, $"Expected published managed asset '{originalStat[managedAsset].FullPath}' to exist.");

            ReplaceFile(Path.Combine("Common", "Program.cs"), Path.Combine(BuildEnvironment.TestAssetsPath, "EntryPoints", "SimpleSourceChange.cs"));

            // Rebuild
            Rebuild(info, config, aot, nativeRelink, invariant, assertAppBundle: !aot);
            var newStat = StatFilesAfterRebuild(pathsDict);
            Assert.True(newStat[managedAsset].Exists, $"Expected rebuilt managed asset '{newStat[managedAsset].FullPath}' to exist.");

            CompareStat(originalStat, newStat, pathsDict);
            await RunForPublishWithWebServer(new BrowserRunOptions(config, TestScenario: "DotnetRun", ExpectedExitCode: 55));
        }
    }
}
