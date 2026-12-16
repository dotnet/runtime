// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

using FluentAssertions;
using Microsoft.DotNet.Cli.Build.Framework;
using Microsoft.DotNet.CoreSetup;
using Microsoft.DotNet.CoreSetup.Test;
using Microsoft.NET.HostModel.AppHost.Tests;
using Microsoft.NET.HostModel.MachO;
using Microsoft.NET.HostModel.MachO.CodeSign.Tests;
using Xunit;

namespace Microsoft.NET.HostModel.Bundle.Tests
{
    public class BundlerConsistencyTests : IClassFixture<BundlerConsistencyTests.SharedTestState>
    {
        private SharedTestState sharedTestState;

        public BundlerConsistencyTests(SharedTestState fixture)
        {
            sharedTestState = fixture;
        }

        private static string BundlerHostName = Binaries.GetExeName(SharedTestState.AppName);
        private Bundler CreateBundlerInstance(BundleOptions bundleOptions = BundleOptions.None, Version version = null, bool macosCodesign = true, OSPlatform? targetOS = null)
            => new Bundler(BundlerHostName, sharedTestState.App.GetUniqueSubdirectory("bundle"), bundleOptions, targetOS ?? Binaries.CurrentOSPlatform, RuntimeInformation.OSArchitecture, version, macosCodesign: macosCodesign);

        [Fact]
        public void EnableCompression_Before60_Fails()
        {
            // compression must be off when targeting pre-6.0
            Assert.Throws<ArgumentException>(() =>
                CreateBundlerInstance(BundleOptions.EnableCompression, new Version(5, 0)));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void InvalidFileSpec_Fails(string invalidSpecPath)
        {
            FileSpec invalidSourcePath = new FileSpec(invalidSpecPath, BundlerHostName);
            Assert.False(invalidSourcePath.IsValid());

            FileSpec invalidBundlePath = new FileSpec(BundlerHostName, invalidSpecPath);
            Assert.False(invalidBundlePath.IsValid());

            Bundler bundler = CreateBundlerInstance();
            Assert.Throws<ArgumentException>(() => bundler.GenerateBundle(new[] { invalidSourcePath }));
            Assert.Throws<ArgumentException>(() => bundler.GenerateBundle(new[] { invalidBundlePath }));
        }

        [Fact]
        public void NoHostInFileSpecs_Fails()
        {
            var appName = Path.GetFileNameWithoutExtension(BundlerHostName);

            // File specification without the apphost
            var fileSpecs = new FileSpec[]
            {
                new FileSpec($"{appName}.dll", $"{appName}.dll"),
                new FileSpec($"{appName}.deps.json", $"{appName}.deps.json"),
                new FileSpec($"{appName}.runtimeconfig.json", $"{appName}.runtimeconfig.json")
            };

            Bundler bundler = CreateBundlerInstance();
            Assert.Throws<ArgumentException>(() => bundler.GenerateBundle(fileSpecs));
        }

        [Fact]
        public void ExactDuplicateEntries()
        {
            string appPath = sharedTestState.App.AppDll;
            string systemLibPath = sharedTestState.SystemDll;

            // File specification with duplicate entries with matching source paths
            var fileSpecs = new FileSpec[]
            {
                new FileSpec(Binaries.AppHost.FilePath, BundlerHostName),
                new FileSpec(appPath, "rel/app.repeat.dll"),
                new FileSpec(appPath, "rel/app.repeat.dll"),
                new FileSpec(systemLibPath, "rel/system.repeat.dll"),
                new FileSpec(systemLibPath, "rel/system.repeat.dll")
            };

            Bundler bundler = CreateBundlerInstance();
            bundler.GenerateBundle(fileSpecs);

            // Exact duplicates are not duplicated in the bundle
            bundler.BundleManifest.Files.Where(entry => entry.RelativePath.Equals("rel/app.repeat.dll")).Single().Type.Should().Be(FileType.Assembly);
            bundler.BundleManifest.Files.Where(entry => entry.RelativePath.Equals("rel/system.repeat.dll")).Single().Type.Should().Be(FileType.Assembly);
        }

        [Fact]
        public void ResolveLinkTargets()
        {
            string appPath = Path.Combine(
                Path.GetDirectoryName(sharedTestState.App.AppDll),
                Path.GetFileNameWithoutExtension(sharedTestState.App.AppDll)
                    + ".link" + Path.GetExtension(sharedTestState.App.AppDll));
            File.CreateSymbolicLink(appPath, sharedTestState.App.AppDll);
            // File specification with duplicate entries with matching source paths
            var fileSpecs = new FileSpec[]
            {
                new FileSpec(Binaries.AppHost.FilePath, BundlerHostName),
                new FileSpec(appPath, "rel/app.repeat.dll")
            };
            Bundler bundler = CreateBundlerInstance();
            bundler.GenerateBundle(fileSpecs);
        }

        [Fact]
        public void DuplicateBundleRelativePath_Fails()
        {
            // File specification with duplicate entries with different source paths
            var fileSpecs = new FileSpec[]
            {
                new FileSpec(Binaries.AppHost.FilePath, BundlerHostName),
                new FileSpec(sharedTestState.App.AppDll, "rel/app.repeat"),
                new FileSpec(sharedTestState.SystemDll, "rel/app.repeat"),
            };

            Bundler bundler = CreateBundlerInstance();
            Assert.Throws<ArgumentException>(() => bundler.GenerateBundle(fileSpecs))
                .Message
                    .Should().Contain("rel/app.repeat")
                    .And.Contain(sharedTestState.App.AppDll);
        }

        [Fact]
        public void FilesWithNonAsciiCharsCanBundle()
        {
            string appPath = sharedTestState.NonAsciiApp.AppDll;
            string systemLibPath = sharedTestState.SystemDll;

            // File specification with non-ASCII characters in the relative paths
            var fileSpecs = new FileSpec[]
            {
                new FileSpec(Binaries.AppHost.FilePath, BundlerHostName),
                new FileSpec(appPath, "中文/app.dll"),
                new FileSpec(appPath, "rel/中文.dll"),
                new FileSpec(systemLibPath, "中文")
            };

            Bundler bundler = CreateBundlerInstance();
            var bundlePath = bundler.GenerateBundle(fileSpecs);

            bundler.BundleManifest.Files.Where(entry => entry.RelativePath.Equals("中文/app.dll")).Single().Type.Should().Be(FileType.Assembly);
            bundler.BundleManifest.Files.Where(entry => entry.RelativePath.Equals("rel/中文.dll")).Single().Type.Should().Be(FileType.Assembly);
            bundler.BundleManifest.Files.Where(entry => entry.RelativePath.Equals("中文")).Single().Type.Should().Be(FileType.Assembly);
        }

        [Fact]
        public void CaseSensitiveBundleRelativePath()
        {
            // File specification with entries with bundle paths differing only in casing
            var fileSpecs = new FileSpec[]
            {
                new FileSpec(Binaries.AppHost.FilePath, BundlerHostName),
                new FileSpec(sharedTestState.App.AppDll, "rel/app.repeat.dll"),
                new FileSpec(sharedTestState.SystemDll, "rel/app.Repeat.dll"),
            };

            Bundler bundler = CreateBundlerInstance();
            bundler.GenerateBundle(fileSpecs);

            bundler.BundleManifest.Files.Where(entry => entry.RelativePath.Equals("rel/app.repeat.dll")).Single().Type.Should().Be(FileType.Assembly);
            bundler.BundleManifest.Files.Where(entry => entry.RelativePath.Equals("rel/app.Repeat.dll")).Single().Type.Should().Be(FileType.Assembly);
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Windows)] // C++/CLI is only supported on Windows.
        public void MixedModeAssembly_IsNativeBinary()
        {
            const string ILOnlyName = "ilonly.dll";
            const string ReadyToRunName = "readytorun.dll";
            const string MixedModeName = "mixedmode.dll";
            string readyToRunPath = Path.Combine(HostTestContext.BuiltDotNet.GreatestVersionSharedFxPath, "System.Private.CoreLib.dll");
            string mixedModePath = Path.Combine(RepoDirectoriesProvider.Default.HostTestArtifacts, "ijw.dll");

            FileSpec[] CreateFileSpecs() =>
            [
                new FileSpec(Binaries.AppHost.FilePath, BundlerHostName),
                new FileSpec(sharedTestState.App.AppDll, ILOnlyName),
                new FileSpec(readyToRunPath, ReadyToRunName),
                new FileSpec(mixedModePath, MixedModeName),
            ];

            // Native binaries are excluded from the bundle by default
            BundleContents contents = CreateBundlerInstance().ComputeBundleContents(CreateFileSpecs());
            Assert.Equal([MixedModeName], contents.ExcludedFiles.Select(f => f.BundleRelativePath));

            Bundler bundler = CreateBundlerInstance(BundleOptions.BundleNativeBinaries);
            bundler.GenerateBundle(CreateFileSpecs());
            bundler.BundleManifest.Files.Single(entry => entry.RelativePath == ILOnlyName).Type.Should().Be(FileType.Assembly);
            bundler.BundleManifest.Files.Single(entry => entry.RelativePath == ReadyToRunName).Type.Should().Be(FileType.Assembly);
            bundler.BundleManifest.Files.Single(entry => entry.RelativePath == MixedModeName).Type.Should().Be(FileType.NativeBinary);
        }

        private (string bundleFileName, string bundleId) CreateSampleBundle(bool bundleMultipleFiles)
        {
            var fileSpecs = new List<FileSpec>()
            {
                new FileSpec(Binaries.AppHost.FilePath, BundlerHostName)
            };
            if (bundleMultipleFiles)
            {
                fileSpecs.Add(new FileSpec(sharedTestState.App.AppDll, "rel/app.repeat.dll"));
            }

            Bundler bundler = CreateBundlerInstance();
            return (bundler.GenerateBundle(fileSpecs), bundler.BundleManifest.BundleID);
        }

        [Fact]
        public void IdenticalBundles_BinaryEqual()
        {
            var firstBundle = CreateSampleBundle(true);
            byte[] firstBundleContent = File.ReadAllBytes(firstBundle.bundleFileName);
            var secondBundle = CreateSampleBundle(true);
            byte[] secondBundleContent = File.ReadAllBytes(secondBundle.bundleFileName);

            firstBundle.bundleId.Should().BeEquivalentTo(secondBundle.bundleId,
                "Deterministic/Reproducible build should produce identical bundle id for identical inputs");
            firstBundleContent.Should().BeEquivalentTo(secondBundleContent,
                "Deterministic/Reproducible build should produce identical binary for identical inputs");
        }

        [Fact]
        public void UniqueBundles_UniqueBundleIds()
        {
            string firstBundle = CreateSampleBundle(true).bundleId;
            string secondBundle = CreateSampleBundle(false).bundleId;

            Assert.NotEqual(firstBundle, secondBundle, StringComparer.Ordinal);
        }

        [Fact]
        public void MultipleDuplicateBundleRelativePath_Fails()
        {
            // File specification with a mix of duplicate entries with different/matching source paths
            string appPath = sharedTestState.App.AppDll;
            string systemLibPath = sharedTestState.SystemDll;
            var fileSpecs = new FileSpec[]
            {
                new FileSpec(Binaries.AppHost.FilePath, BundlerHostName),
                new FileSpec(appPath, "rel/app.repeat.dll"),
                new FileSpec(appPath, "rel/app.repeat.dll"),
                new FileSpec(appPath, "rel/system.repeat.dll"),
                new FileSpec(systemLibPath, "rel/system.repeat.dll"),
            };

            Bundler bundler = CreateBundlerInstance();
            Assert.Throws<ArgumentException>(() => bundler.GenerateBundle(fileSpecs))
                .Message
                    .Should().Contain("rel/system.repeat.dll")
                    .And.NotContain("rel/app.repeat.dll")
                    .And.Contain(appPath)
                    .And.Contain(systemLibPath);
        }

        [Fact]
        public void BaseNameComputation()
        {
            // Create an app with multiple periods in its name to check that baseName computation
            // (and consequently deps.json and runtimeconfig.json name computations) in the bundler
            // work correctly in the presence of "."s in the hostName.
            using (var app = TestApp.CreateEmpty("App.With.Periods"))
            {
                app.PopulateFrameworkDependent(Constants.MicrosoftNETCoreApp, HostTestContext.MicrosoftNETCoreAppVersion);

                string hostName = Path.GetFileName(app.AppExe);
                string depsJsonName = Path.GetFileName(app.DepsJson);
                string runtimeConfigName = Path.GetFileName(app.RuntimeConfigJson);
                FileSpec[] fileSpecs = new FileSpec[]
                {
                    new FileSpec(Binaries.AppHost.FilePath, hostName),
                    new FileSpec(app.AppDll, Path.GetRelativePath(app.Location, app.AppDll)),
                    new FileSpec(app.DepsJson, depsJsonName),
                    new FileSpec(app.RuntimeConfigJson, runtimeConfigName),
                };

                var bundleDir = new DirectoryInfo(app.GetUniqueSubdirectory("bundle"));
                var bundler = new Bundler(hostName, bundleDir.FullName, BundleOptions.None, Binaries.CurrentOSPlatform, RuntimeInformation.OSArchitecture);
                bundler.GenerateBundle(fileSpecs);


                bundler.BundleManifest.Files.Where(entry => entry.RelativePath.Equals(depsJsonName)).Single().Type.Should().Be(FileType.DepsJson);
                bundler.BundleManifest.Files.Where(entry => entry.RelativePath.Equals(runtimeConfigName)).Single().Type.Should().Be(FileType.RuntimeConfigJson);
                bundleDir.Should().NotHaveFile(depsJsonName);
                bundleDir.Should().NotHaveFile(runtimeConfigName);
            }
        }

        [InlineData(BundleOptions.None)]
        [InlineData(BundleOptions.BundleNativeBinaries)]
        [InlineData(BundleOptions.BundleOtherFiles)]
        [InlineData(BundleOptions.BundleAllContent)]
        [InlineData(BundleOptions.BundleSymbolFiles)]
        [Theory]
        public void BundleOptions_IncludedExcludedFiles(BundleOptions options)
        {
            TestApp app = sharedTestState.App;
            string devJsonName = Path.GetFileName(app.RuntimeDevConfigJson);
            string appSymbolName = $"{app.Name}.pdb";
            string otherContentName = "other.txt";
            FileSpec[] fileSpecs = new FileSpec[]
            {
                new FileSpec(Binaries.AppHost.FilePath, BundlerHostName),
                new FileSpec(app.AppDll, Path.GetRelativePath(app.Location, app.AppDll)),
                new FileSpec(app.DepsJson, Path.GetRelativePath(app.Location, app.DepsJson)),
                new FileSpec(app.RuntimeConfigJson, Path.GetRelativePath(app.Location, app.RuntimeConfigJson)),
                new FileSpec(app.RuntimeConfigJson, devJsonName),
                new FileSpec(Path.Combine(app.Location, appSymbolName), appSymbolName),
                new FileSpec(Binaries.CoreClr.FilePath, Binaries.CoreClr.FileName),
                new FileSpec(app.RuntimeConfigJson, otherContentName),
            };

            Bundler bundler = CreateBundlerInstance(options);
            bundler.GenerateBundle(fileSpecs);

            // App's dll, .deps.json, and .runtimeconfig.json should always be bundled
            Assert.True(bundler.BundleManifest.Contains(Path.GetFileName(app.AppDll)));
            Assert.True(bundler.BundleManifest.Contains(Path.GetFileName(app.DepsJson)));
            Assert.True(bundler.BundleManifest.Contains(Path.GetFileName(app.RuntimeConfigJson)));

            // App's .runtimeconfig.dev.json is always excluded
            Assert.False(bundler.BundleManifest.Contains(devJsonName));

            // Symbols should only be bundled if option is explicitly set
            bundler.BundleManifest.Contains(appSymbolName).Should().Be(options.HasFlag(BundleOptions.BundleSymbolFiles));

            // Native libararies should only be bundled if option is explicitly set
            bundler.BundleManifest.Contains(Binaries.CoreClr.FileName).Should().Be(options.HasFlag(BundleOptions.BundleNativeBinaries));

            // Other files should only be bundled if option is explicitly set
            bundler.BundleManifest.Contains(otherContentName).Should().Be(options.HasFlag(BundleOptions.BundleOtherFiles));
        }

        [InlineData(BundleOptions.None)]
        [InlineData(BundleOptions.BundleNativeBinaries)]
        [InlineData(BundleOptions.BundleOtherFiles)]
        [InlineData(BundleOptions.BundleAllContent)]
        [InlineData(BundleOptions.BundleSymbolFiles)]
        [Theory]
        public void ComputeBundleContents(BundleOptions options)
        {
            TestApp app = sharedTestState.App;
            string devJsonName = Path.GetFileName(app.RuntimeDevConfigJson);
            string appSymbolName = $"{app.Name}.pdb";
            string otherContentName = "other.txt";
            FileSpec[] fileSpecs = new FileSpec[]
            {
                new FileSpec(Binaries.AppHost.FilePath, BundlerHostName),
                new FileSpec(app.AppDll, Path.GetRelativePath(app.Location, app.AppDll)),
                new FileSpec(app.DepsJson, Path.GetRelativePath(app.Location, app.DepsJson)),
                new FileSpec(app.RuntimeConfigJson, Path.GetRelativePath(app.Location, app.RuntimeConfigJson)),
                new FileSpec(app.RuntimeConfigJson, devJsonName),
                new FileSpec(Path.Combine(app.Location, appSymbolName), appSymbolName),
                new FileSpec(Binaries.CoreClr.FilePath, Binaries.CoreClr.FileName),
                new FileSpec(app.RuntimeConfigJson, otherContentName),
            };

            Bundler bundler = CreateBundlerInstance(options);
            BundleContents contents = bundler.ComputeBundleContents(fileSpecs);

            // App's dll, .deps.json, and .runtimeconfig.json should always be included
            Assert.Contains(contents.IncludedFiles, f => f.BundleRelativePath == Path.GetFileName(app.AppDll));
            Assert.Contains(contents.IncludedFiles, f => f.BundleRelativePath == Path.GetFileName(app.DepsJson));
            Assert.Contains(contents.IncludedFiles, f => f.BundleRelativePath == Path.GetFileName(app.RuntimeConfigJson));

            // Host should be identified separately
            Assert.Equal(BundlerHostName, contents.Host.BundleRelativePath);
            Assert.DoesNotContain(contents.IncludedFiles, f => f.BundleRelativePath == BundlerHostName);
            Assert.DoesNotContain(contents.ExcludedFiles, f => f.BundleRelativePath == BundlerHostName);

            // App's .runtimeconfig.dev.json is ignored (not in either list)
            Assert.DoesNotContain(contents.IncludedFiles, f => f.BundleRelativePath == devJsonName);
            Assert.DoesNotContain(contents.ExcludedFiles, f => f.BundleRelativePath == devJsonName);

            // Symbols
            if (options.HasFlag(BundleOptions.BundleSymbolFiles))
            {
                Assert.Contains(contents.IncludedFiles, f => f.BundleRelativePath == appSymbolName);
                Assert.DoesNotContain(contents.ExcludedFiles, f => f.BundleRelativePath == appSymbolName);
            }
            else
            {
                Assert.Contains(contents.ExcludedFiles, f => f.BundleRelativePath == appSymbolName);
                Assert.DoesNotContain(contents.IncludedFiles, f => f.BundleRelativePath == appSymbolName);
            }

            // Native libraries
            if (options.HasFlag(BundleOptions.BundleNativeBinaries))
            {
                Assert.Contains(contents.IncludedFiles, f => f.BundleRelativePath == Binaries.CoreClr.FileName);
                Assert.DoesNotContain(contents.ExcludedFiles, f => f.BundleRelativePath == Binaries.CoreClr.FileName);
            }
            else
            {
                Assert.Contains(contents.ExcludedFiles, f => f.BundleRelativePath == Binaries.CoreClr.FileName);
                Assert.DoesNotContain(contents.IncludedFiles, f => f.BundleRelativePath == Binaries.CoreClr.FileName);
            }

            // Other files
            if (options.HasFlag(BundleOptions.BundleOtherFiles))
            {
                Assert.Contains(contents.IncludedFiles, f => f.BundleRelativePath == otherContentName);
                Assert.DoesNotContain(contents.ExcludedFiles, f => f.BundleRelativePath == otherContentName);
            }
            else
            {
                Assert.Contains(contents.ExcludedFiles, f => f.BundleRelativePath == otherContentName);
                Assert.DoesNotContain(contents.IncludedFiles, f => f.BundleRelativePath == otherContentName);
            }

        }

        [Fact]
        public void ComputeBundleContents_GenerateBundle()
        {
            TestApp app = sharedTestState.App;
            FileSpec[] fileSpecs = new FileSpec[]
            {
                new FileSpec(Binaries.AppHost.FilePath, BundlerHostName),
                new FileSpec(app.AppDll, Path.GetRelativePath(app.Location, app.AppDll)),
                new FileSpec(app.DepsJson, Path.GetRelativePath(app.Location, app.DepsJson)),
                new FileSpec(app.RuntimeConfigJson, Path.GetRelativePath(app.Location, app.RuntimeConfigJson)),
                new FileSpec(Binaries.CoreClr.FilePath, Binaries.CoreClr.FileName),
            };

            // Generate bundle directly from file specs
            Bundler directBundler = CreateBundlerInstance();
            directBundler.GenerateBundle(fileSpecs);

            // Generate bundle via ComputeBundleContents + GenerateBundle(BundleContents)
            Bundler computedBundler = CreateBundlerInstance();
            BundleContents contents = computedBundler.ComputeBundleContents(fileSpecs);
            computedBundler.GenerateBundle(contents);

            // Both paths should produce bundles with the same manifest entries
            var directEntries = directBundler.BundleManifest.Files.Select(f => (f.RelativePath, f.Size, f.CompressedSize, f.Type)).OrderBy(e => e.RelativePath);
            var computedEntries = computedBundler.BundleManifest.Files.Select(f => (f.RelativePath, f.Size, f.CompressedSize, f.Type)).OrderBy(e => e.RelativePath);
            Assert.Equal(directEntries, computedEntries);
        }

        [Fact]
        public void FileSizes()
        {
            var app = sharedTestState.App;
            List<FileSpec> fileSpecs = new List<FileSpec>
            {
                new FileSpec(Binaries.AppHost.FilePath, BundlerHostName),
                new FileSpec(app.AppDll, Path.GetRelativePath(app.Location, app.AppDll)),
                new FileSpec(app.DepsJson, Path.GetRelativePath(app.Location, app.DepsJson)),
                new FileSpec(app.RuntimeConfigJson, Path.GetRelativePath(app.Location, app.RuntimeConfigJson)),
            };
            fileSpecs.AddRange(SingleFileTestApp.GetRuntimeFilesToBundle());

            Bundler bundler = CreateBundlerInstance();
            bundler.GenerateBundle(fileSpecs);
            foreach (FileEntry file in bundler.BundleManifest.Files)
            {
                var spec = fileSpecs.Single(f => f.BundleRelativePath == file.RelativePath);
                Assert.True(file.Size == new FileInfo(spec.SourcePath).Length);
            }
        }

        [Fact]
        public void AssemblyAlignment()
        {
            var app = sharedTestState.App;
            List<FileSpec> fileSpecs = new List<FileSpec>
            {
                new FileSpec(Binaries.AppHost.FilePath, BundlerHostName),
                new FileSpec(app.AppDll, Path.GetRelativePath(app.Location, app.AppDll)),
            };
            fileSpecs.AddRange(SingleFileTestApp.GetRuntimeFilesToBundle());

            Bundler bundler = CreateBundlerInstance();
            bundler.GenerateBundle(fileSpecs);

            var alignment = OperatingSystem.IsLinux() && RuntimeInformation.OSArchitecture == Architecture.Arm64 ? 4096 : (OperatingSystem.IsLinux() && RuntimeInformation.OSArchitecture == Architecture.LoongArch64 ? 16384 : 16);
            bundler.BundleManifest.Files.ForEach(file =>
                Assert.True((file.Type != FileType.Assembly) || (file.Offset % alignment == 0)));
        }

        [Fact]
        public void LongFileNames()
        {
            var app = sharedTestState.App;
            List<FileSpec> fileSpecs = new List<FileSpec>
            {
                new FileSpec(Binaries.AppHost.FilePath, BundlerHostName),
                new FileSpec(app.AppDll, Path.Join(
                    Path.GetDirectoryName(Path.GetRelativePath(app.Location, app.AppDll)),
                    Path.GetFileNameWithoutExtension(app.AppDll) + new string('a', 260) + Path.GetExtension(app.AppDll))),
            };

            fileSpecs.AddRange(SingleFileTestApp.GetRuntimeFilesToBundle());
            Bundler bundler = CreateBundlerInstance();
            // Debug asserts in the Manifest and Bundler should catch size calculation issues related to long file names
            var bundledPath = bundler.GenerateBundle(fileSpecs);

            fileSpecs.Add(new FileSpec(app.AppDll, Path.Join(
                Path.GetDirectoryName(Path.GetRelativePath(app.Location, app.AppDll)),
                Path.GetFileNameWithoutExtension(app.AppDll) + new string('a', 16385) + Path.GetExtension(app.AppDll))));
            Assert.Throws<ArgumentException>(() =>
            {
                // This should throw an exception due to the long file name exceeding the maximum allowed length
                bundler.GenerateBundle(fileSpecs);
            });
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void MacOSBundleIsCodeSigned(bool shouldCodesign)
        {
            TestApp app = sharedTestState.App;
            FileSpec[] fileSpecs = new FileSpec[]
            {
                new FileSpec(CreateAppHost.PrepareMockMachAppHostFile(app.Location, singleFile: true), BundlerHostName),
                new FileSpec(app.AppDll, Path.GetRelativePath(app.Location, app.AppDll)),
                new FileSpec(app.DepsJson, Path.GetRelativePath(app.Location, app.DepsJson)),
                new FileSpec(app.RuntimeConfigJson, Path.GetRelativePath(app.Location, app.RuntimeConfigJson)),
            };

            Bundler bundler = CreateBundlerInstance(targetOS: OSPlatform.OSX, macosCodesign: shouldCodesign);
            string bundledApp = bundler.GenerateBundle(fileSpecs);

            Assert.Equal(shouldCodesign, SigningTests.IsSigned(bundledApp));
        }

        public class SharedTestState : IDisposable
        {
            public const string AppName = "HelloWorld";
            public TestApp App { get; }
            public TestApp NonAsciiApp { get; }
            public string SystemDll { get; }

            public SharedTestState()
            {
                App = TestApp.CreateFromBuiltAssets(AppName);
                NonAsciiApp = TestApp.CreateFromBuiltAssets("HelloWorld_中文");

                SystemDll = Path.Combine(HostTestContext.BuiltDotNet.GreatestVersionSharedFxPath, "System.dll");
            }

            public void Dispose()
            {
                App.Dispose();
                NonAsciiApp.Dispose();
            }
        }
    }
}
