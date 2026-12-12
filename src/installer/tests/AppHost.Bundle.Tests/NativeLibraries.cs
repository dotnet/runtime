// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.DotNet.Cli.Build.Framework;
using Microsoft.DotNet.CoreSetup.Test;
using Microsoft.Extensions.DependencyModel;
using Microsoft.NET.HostModel.Bundle;
using Xunit;

namespace AppHost.Bundle.Tests
{
    public class NativeLibraries : IClassFixture<NativeLibraries.SharedTestState>
    {
        private SharedTestState sharedTestState;

        public NativeLibraries(NativeLibraries.SharedTestState fixture)
        {
            sharedTestState = fixture;
        }

        [Fact]
        public void PInvoke_FrameworkDependent() => PInvoke(false, false);

        [Fact]
        public void PInvoke_FrameworkDependent_BundleNative() => PInvoke(false, true);

        [Fact]
        public void PInvoke_SelfContained() => PInvoke(true, false);

        [Fact]
        public void PInvoke_SelfContained_BundleNative() => PInvoke(true, true);

        private void PInvoke(bool selfContained, bool bundleNative)
        {
            (string app, string extractionRoot) = sharedTestState.GetApp(selfContained, bundleNative);
            Command.Create(app, "load_native_library_pinvoke")
                .CaptureStdErr()
                .CaptureStdOut()
                .DotNetRoot(selfContained ? null : HostTestContext.BuiltDotNet.BinPath)
                // Specify an extraction root that will get cleaned up by the test app artifact
                .EnvironmentVariable(Constants.BundleExtractBase.EnvironmentVariable, extractionRoot)
                .Execute()
                .Should().Pass()
                .And.CallPInvoke(null, true)
                .And.CallPInvoke(DllImportSearchPath.AssemblyDirectory, true)
                .And.CallPInvoke(DllImportSearchPath.System32, false);
        }

        [Fact]
        public void TryLoad_FrameworkDependent() => TryLoad(false, false);

        [Fact]
        public void TryLoad_FrameworkDependent_BundleNative() => TryLoad(false, true);

        [Fact]
        public void TryLoad_SelfContained() => TryLoad(true, false);

        [Fact]
        public void TryLoad_SelfContained_BundleNative() => TryLoad(true, true);

        private void TryLoad(bool selfContained, bool bundleNative)
        {
            (string app, string extractionRoot) = sharedTestState.GetApp(selfContained, bundleNative);
            Command.Create(app, "load_native_library_api")
                .CaptureStdErr()
                .CaptureStdOut()
                .DotNetRoot(selfContained ? null : HostTestContext.BuiltDotNet.BinPath)
                // Specify an extraction root that will get cleaned up by the test app artifact
                .EnvironmentVariable(Constants.BundleExtractBase.EnvironmentVariable, extractionRoot)
                .Execute()
                .Should().Pass()
                .And.TryLoadLibrary(null, true)
                .And.TryLoadLibrary(DllImportSearchPath.AssemblyDirectory, true)
                .And.TryLoadLibrary(DllImportSearchPath.System32, false);
        }

        internal static string GetLibraryName(DllImportSearchPath? flags)
        {
            string name = Path.GetFileNameWithoutExtension(Binaries.HostPolicy.MockName);
            return flags switch
            {
                DllImportSearchPath.AssemblyDirectory => $"{name}-{nameof(DllImportSearchPath.AssemblyDirectory)}",
                DllImportSearchPath.System32 => $"{name}-{nameof(DllImportSearchPath.System32)}",
                _ => name
            };
        }

        [Theory]
        [PlatformSpecific(TestPlatforms.Windows)] // C++/CLI is only supported on Windows.
        [InlineData(false)]
        [InlineData(true)]
        public void MixedModeAssembly(bool bundleNative)
        {
            const string IjwLibraryName = "ijw";
            using SingleFileTestApp app = SingleFileTestApp.CreateSelfContained("HelloWorld");

            // Stage the C++/CLI test library and its native dependencies together so the
            // bundler keeps them together, whether beside the app or in the extraction directory.
            File.Copy(Path.Combine(RepoDirectoriesProvider.Default.HostTestArtifacts, $"{IjwLibraryName}.dll"), Path.Combine(app.NonBundledLocation, $"{IjwLibraryName}.dll"));
            File.Copy(Path.Combine(RepoDirectoriesProvider.Default.HostArtifacts, "ijwhost.dll"), Path.Combine(app.NonBundledLocation, "ijwhost.dll"));
            string ijwDependencies = Path.Combine(RepoDirectoriesProvider.Default.HostTestArtifacts, "ijw-deps");
            if (Directory.Exists(ijwDependencies))
            {
                foreach (string file in Directory.EnumerateFiles(ijwDependencies))
                {
                    File.Copy(file, Path.Combine(app.NonBundledLocation, Path.GetFileName(file)));
                }
            }

            AddRuntimeAssemblyToDepsJson(Path.Combine(app.NonBundledLocation, $"{app.AppName}.deps.json"), IjwLibraryName);

            string singleFile = app.Bundle(bundleNative ? BundleOptions.BundleNativeBinaries : BundleOptions.None, out Manifest manifest);
            string extractionRoot = app.GetNewExtractionRootPath();
            Command.Create(singleFile, "call_cpp_cli")
                .CaptureStdErr()
                .CaptureStdOut()
                .EnvironmentVariable(Constants.BundleExtractBase.EnvironmentVariable, extractionRoot)
                .Execute()
                .Should().Pass()
                .And.HaveStdOutContaining("[C++/CLI] ")
                .And.HaveStdOutContaining("AssemblyLoadContext = \"Default\"");

            // Mixed-mode assemblies must be loaded from disk: next to the app, or extracted when native binaries are bundled
            string expectedDirectory = bundleNative
                ? app.GetExtractionDir(extractionRoot, manifest).FullName
                : Path.GetDirectoryName(singleFile);
            Assert.True(File.Exists(Path.Combine(expectedDirectory, $"{IjwLibraryName}.dll")));
        }

        private static void AddRuntimeAssemblyToDepsJson(string depsJson, string assemblyName)
        {
            DependencyContext context;
            using (FileStream fileStream = File.OpenRead(depsJson))
            using (DependencyContextJsonReader reader = new DependencyContextJsonReader())
            {
                context = reader.Read(fileStream);
            }

            DependencyContext newContext = new DependencyContext(
                context.Target,
                context.CompilationOptions,
                context.CompileLibraries,
                context.RuntimeLibraries.Append(new RuntimeLibrary(
                    "project",
                    assemblyName,
                    "1.0.0",
                    string.Empty,
                    [new RuntimeAssetGroup(string.Empty, $"{assemblyName}.dll")],
                    [],
                    [],
                    [],
                    serviceable: false)),
                context.RuntimeGraph);

            using (FileStream fileStream = File.Create(depsJson))
            {
                new DependencyContextWriter().Write(newContext, fileStream);
            }
        }

        public class SharedTestState : IDisposable
        {
            private SingleFileTestApp _frameworkDependentApp;
            private SingleFileTestApp _selfContainedApp;

            private string _frameworkDependentBundle;
            private string _selfContainedBundle;

            private string _frameworkDependentBundle_BundleNative;
            private string _selfContainedBundle_BundleNative;

            public SharedTestState()
            {
                _frameworkDependentApp = SingleFileTestApp.CreateFrameworkDependent("HelloWorld");
                _selfContainedApp = SingleFileTestApp.CreateSelfContained("HelloWorld");

                // Copy over mockhostpolicy - the app will try to load this
                string[] names = [GetLibraryName(null), GetLibraryName(DllImportSearchPath.AssemblyDirectory), GetLibraryName(DllImportSearchPath.System32)];
                foreach (string name in names)
                {
                    string fileName = $"{name}{Path.GetExtension(Binaries.HostPolicy.MockName)}";
                    File.Copy(Binaries.HostPolicy.MockPath, Path.Combine(_frameworkDependentApp.NonBundledLocation, fileName));
                    File.Copy(Binaries.HostPolicy.MockPath, Path.Combine(_selfContainedApp.NonBundledLocation, fileName));
                }

                _frameworkDependentBundle = _frameworkDependentApp.Bundle();
                _selfContainedBundle = _selfContainedApp.Bundle();

                _frameworkDependentBundle_BundleNative = _frameworkDependentApp.Bundle(BundleOptions.BundleNativeBinaries);
                _selfContainedBundle_BundleNative = _selfContainedApp.Bundle(BundleOptions.BundleNativeBinaries);
            }

            public (string AppPath, string ExtractionRoot) GetApp(bool selfContained, bool bundleNative)
            {
                string app = (selfContained, bundleNative) switch
                {
                    (true, true) => _selfContainedBundle_BundleNative,
                    (true, false) => _selfContainedBundle,
                    (false, true) => _frameworkDependentBundle_BundleNative,
                    (false, false) => _frameworkDependentBundle
                };
                string extractionRoot = null;
                if (bundleNative)
                {
                    extractionRoot = selfContained
                        ? _selfContainedApp.GetNewExtractionRootPath()
                        : _frameworkDependentApp.GetNewExtractionRootPath();
                }

                return (app, extractionRoot);
            }

            public void Dispose()
            {
                _frameworkDependentApp.Dispose();
                _selfContainedApp.Dispose();
            }
        }
    }

    public static class NativeLibrariesResultExtensions
    {
        public static FluentAssertions.AndConstraint<CommandResultAssertions> CallPInvoke(this CommandResultAssertions assertion, DllImportSearchPath? flags, bool success)
        {
            var constraint = assertion.HaveStdOutContaining($"Loading {NativeLibraries.GetLibraryName(flags)} via P/Invoke (flags: {(flags.HasValue ? flags : "default")}) {(success ? "succeeded" : "failed")}");
            if (!success)
                constraint = constraint.And.HaveStdOutContaining(typeof(DllNotFoundException).FullName);

            return constraint;
        }

        public static FluentAssertions.AndConstraint<CommandResultAssertions> TryLoadLibrary(this CommandResultAssertions assertion, DllImportSearchPath? flags, bool success)
        {
            return assertion.HaveStdOutContaining($"Loading {NativeLibraries.GetLibraryName(flags)} via NativeLibrary API (flags: {(flags.HasValue ? flags : "default")}) {(success ? "succeeded" : "failed")}");
        }
    }
}
