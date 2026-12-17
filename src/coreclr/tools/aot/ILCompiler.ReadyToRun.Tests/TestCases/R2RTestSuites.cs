// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

extern alias crossgen2;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using ILCompiler.ReadyToRun.Tests.TestCasesRunner;
using ILCompiler.Reflection.ReadyToRun;
using Internal.ReadyToRunConstants;
using Internal.Runtime;
using DwarfHelper = crossgen2::ILCompiler.ObjectWriter.DwarfHelper;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace ILCompiler.ReadyToRun.Tests.TestCases;

/// <summary>
/// xUnit test suites for R2R cross-module resolution tests.
/// Each test method builds assemblies with Roslyn, crossgen2's them, and validates the R2R output.
/// </summary>
public class R2RTestSuites
{
    private static readonly KeyValuePair<string, string> RuntimeAsyncFeature = new("runtime-async", "on");
    private readonly ITestOutputHelper _output;

    public R2RTestSuites(ITestOutputHelper output)
    {
        _output = output;
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    [InlineData(false)]
    [InlineData(true)]
    public void WasmSingleVirtualIPNeedsNoFrameStore(bool optimize)
    {
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(WasmSingleVirtualIPNeedsNoFrameStore),
            SourceResourceNames = ["ManagedHelpers/HelperCalls.cs"],
        };
        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(WasmSingleVirtualIPNeedsNoFrameStore),
            [
                new(nameof(WasmSingleVirtualIPNeedsNoFrameStore), [new CrossgenAssembly(input)])
                {
                    Options = optimize ? [Crossgen2Option.Optimize] : [],
                    OutputFileExtension = ".wasm",
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            WebcilImageReader webcilReader = Assert.IsType<WebcilImageReader>(reader.CompositeReader);
            List<ReadyToRunMethod> methods = R2RAssert.GetAllMethods(reader);
            foreach ((string name, bool hasEH) in new[] { ("Sum", false), ("SumWithFinally", true) })
            {
                ReadyToRunMethod method = Assert.Single(methods,
                    method => method.SignatureString.Contains($"HelperCalls.{name}(", StringComparison.Ordinal));
                RuntimeFunction root = method.RuntimeFunctions[0];
                ILCompiler.Reflection.ReadyToRun.Wasm32.UnwindInfo unwind =
                    Assert.IsType<ILCompiler.Reflection.ReadyToRun.Wasm32.UnwindInfo>(root.UnwindInfo);
                Assert.Equal(!hasEH, unwind.VirtualIPCount == 4);
                WebcilImageReader.WasmFunctionInfo body = ResolveWasmBody(reader, webcilReader, method);
                ReadOnlySpan<byte> code = body.Image.AsSpan(body.InstructionOffset, body.InstructionLength);
                // i32.store with alignment 1 and frame-header offset 4.
                Assert.Equal(hasEH, code.IndexOf(new byte[] { 0x36, 0x00, 0x04 }) >= 0);
            }
        }
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    [InlineData(false)]
    [InlineData(true)]
    public void OptionalPInvokeTargetsAreNotEager(bool directModule)
    {
        List<string> additionalArgs =
        [
            TestPaths.SystemPrivateCoreLibPath,
            "--parallelism", "2", "--codegenopt", "JitNoInline=1",
        ];
        if (directModule)
        {
            additionalArgs.Add("--directpinvoke:libSystem.Globalization.Native");
        }

        CompiledAssembly input = new()
        {
            AssemblyName = nameof(OptionalPInvokeTargetsAreNotEager),
            SourceResourceNames = ["ManagedHelpers/HelperCalls.cs"],
        };
        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(OptionalPInvokeTargetsAreNotEager),
            [
                new(nameof(OptionalPInvokeTargetsAreNotEager), [new CrossgenAssembly(input)])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    AdditionalArgs = additionalArgs,
                    OutputFileExtension = ".wasm",
                    Validate = Validate,
                },
            ]));

        void Validate(ReadyToRunReader reader)
        {
            SignatureFormattingOptions formattingOptions = new();
            List<bool> globalizationTargets = new();
            foreach (ReadyToRunImportSection section in reader.ImportSections)
            {
                foreach (ReadyToRunImportSection.ImportSectionEntry entry in section.Entries)
                {
                    if (entry.Signature?.FixupKind == ReadyToRunFixupKind.PInvokeTarget &&
                        entry.Signature.ToString(formattingOptions).Contains("Globalization.", StringComparison.Ordinal))
                    {
                        globalizationTargets.Add((section.Flags & ReadyToRunImportSectionFlags.Eager) != 0);
                    }
                }
            }
            Assert.NotEmpty(globalizationTargets);
            Assert.Equal(directModule, globalizationTargets.Contains(true));
        }
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsBrowserWasmTarget))]
    [InlineData(null, false)]
    [InlineData("cold-methods.wasm", false)]
    [InlineData(null, true)]
    public void AuxiliaryModuleMetadataDescribesPrimaryRuntimeFunctions(string? auxiliaryModuleFileName, bool withProfile)
    {
        List<string> additionalArgs = ["--unrooted-input-file-paths", TestPaths.SystemPrivateCoreLibPath];
        if (auxiliaryModuleFileName is not null)
        {
            additionalArgs.Add("--auxiliary-modules");
            additionalArgs.Add(auxiliaryModuleFileName);
        }

        CompiledAssembly input = new()
        {
            AssemblyName = nameof(AuxiliaryModuleMetadataDescribesPrimaryRuntimeFunctions),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };
        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(AuxiliaryModuleMetadataDescribesPrimaryRuntimeFunctions),
            [
                new(nameof(AuxiliaryModuleMetadataDescribesPrimaryRuntimeFunctions), [new CrossgenAssembly(input)])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    AdditionalArgs = additionalArgs,
                    MibcMethods = withProfile ? [new(input.AssemblyName, "Webcil.WasmWebcilModule", "FixupLeaf")] : [],
                    OutputFileExtension = ".wasm",
                    Validate = Validate,
                },
            ]));

        void Validate(ReadyToRunReader reader)
        {
            if (auxiliaryModuleFileName is not null)
            {
                WasmR2RAssert.AssertPrimaryOnlyAuxiliaryMetadata(reader);
                Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(reader.Filename)!, auxiliaryModuleFileName)));
            }
            else
            {
                Assert.False(reader.ReadyToRunHeader.Sections.ContainsKey(ReadyToRunSectionType.AuxiliaryModuleMetadata));
                Assert.False(File.Exists(Path.ChangeExtension(reader.Filename, ".entrypoints.wasm")));
            }
        }
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsBrowserWasmTarget))]
    public void AuxiliaryEntryPointsAreDisjointAndActivatedWithBodies()
    {
        const string AuxiliaryFileName = "cold-methods.wasm";
        ReadyToRunReader? unsplit = null;
        string? nodePath = null;
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(AuxiliaryEntryPointsAreDisjointAndActivatedWithBodies),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };
        List<MibcMethod> profile =
        [
            new(input.AssemblyName, "Webcil.WasmWebcilModule", "FixupLeaf"),
            new(input.AssemblyName, "Webcil.WasmWebcilModule+ReceiverMapValue", "RoundTrip"),
            new(input.AssemblyName, "Webcil.WasmWebcilModule", "ReadGenericTypeToken")
            {
                GenericArguments = ["System.Int32, System.Private.CoreLib"],
            },
        ];
        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(AuxiliaryEntryPointsAreDisjointAndActivatedWithBodies),
            [
                new("UnsplitEntryPoints", [new CrossgenAssembly(input)])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    MibcMethods = profile,
                    OutputFileExtension = ".wasm",
                    Validate = reader => unsplit = reader,
                },
                new(nameof(AuxiliaryEntryPointsAreDisjointAndActivatedWithBodies), [new CrossgenAssembly(input)])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    AdditionalArgs = ["--auxiliary-modules", AuxiliaryFileName],
                    MibcMethods = profile,
                    OutputFileExtension = ".wasm",
                    Validate = reader =>
                    {
                        WasmR2RAssert.AssertAuxiliaryModule(reader, AuxiliaryFileName);
                        nodePath = FindNodePath();
                        _output.WriteLine(nodePath is null
                            ? "Node not found; emitted-module execution was not run."
                            : $"Validating emitted modules and EntryPoints activation with {nodePath}.");
                        Assert.NotNull(unsplit);
                        WasmR2RAssert.AssertAuxiliaryEntryPoints(reader, unsplit, input.FilePath, nodePath);
                    },
                },
            ]));
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsBrowserWasmTarget))]
    [InlineData(0, 3)]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void AuxiliaryRuntimeFunctionsHandleSmallRanges(int primaryCount, int auxiliaryCount)
    {
        const string AuxiliaryFileName = "cold-methods.wasm";
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(AuxiliaryRuntimeFunctionsHandleSmallRanges),
            SourceResourceNames = ["Webcil/AuxiliaryRuntimeFunctionsSmallRanges.cs"],
        };
        // An abstract profiled method keeps the profile nonempty without adding a primary body.
        List<MibcMethod> profile = [new(input.AssemblyName, "IAuxiliaryRuntimeFunctionsProfile", "ProfileOnly")];
        string[] names = ["First", "Second", "Third"];
        for (int i = 0; i < primaryCount; i++)
            profile.Add(new(input.AssemblyName, "AuxiliaryRuntimeFunctionsSmallRanges", names[i]));

        string? nodePath = FindNodePath();
        _output.WriteLine(nodePath is null
            ? "Node not found; emitted-module execution was not run."
            : $"Validating small auxiliary ranges with {nodePath}.");
        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(AuxiliaryRuntimeFunctionsHandleSmallRanges),
            [
                new("Split", [new CrossgenAssembly(input)])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    AdditionalArgs = ["--auxiliary-modules", AuxiliaryFileName],
                    MibcMethods = profile,
                    OutputFileExtension = ".wasm",
                    Validate = reader =>
                    {
                        WasmR2RAssert.AssertAuxiliaryRuntimeFunctionRange(reader, input.FilePath, primaryCount, auxiliaryCount, nodePath);
                    },
                },
            ]));
    }

    private static string? FindNodePath()
    {
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            string candidate = Path.Combine(directory, System.OperatingSystem.IsWindows() ? "node.exe" : "node");
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsBrowserWasmTarget))]
    public void AuxiliaryModuleContainsProfileColdMethodBodies()
    {
        const string AuxiliaryFileName = "profile cold methods.wasm";
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(AuxiliaryModuleContainsProfileColdMethodBodies),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };
        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(AuxiliaryModuleContainsProfileColdMethodBodies),
            [
                new(nameof(AuxiliaryModuleContainsProfileColdMethodBodies), [new CrossgenAssembly(input)])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    AdditionalArgs = ["--auxiliary-modules", AuxiliaryFileName, "--wasm-debug-info=name,symbol-map", "--perfmap", "--perfmap-format-version", "1"],
                    MibcMethods = [new(input.AssemblyName, "Webcil.WasmWebcilModule", "FixupLeaf")],
                    OutputFileExtension = ".wasm",
                    Validate = reader =>
                    {
                        WasmR2RAssert.AssertAuxiliaryModule(reader, AuxiliaryFileName, checkSymbolMaps: true);
                        WasmR2RAssert.AssertAuxiliaryPerfMaps(reader, AuxiliaryFileName, "FixupLeaf", "AddIntegers");
                    },
                },
            ]));
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsBrowserWasmTarget))]
    public void AuxiliaryModuleCanBeEmittedWithComponentBundle()
    {
        const string AuxiliaryFileName = "cold methods.wasm";
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        try
        {
            string bundlePath = Path.Combine(directory.FullName, "App.components.wasm");
            CompiledAssembly input = new()
            {
                AssemblyName = nameof(AuxiliaryModuleCanBeEmittedWithComponentBundle),
                SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
            };
            new R2RTestRunner(_output).Run(new R2RTestCase(
                nameof(AuxiliaryModuleCanBeEmittedWithComponentBundle),
                [
                    new(nameof(AuxiliaryModuleCanBeEmittedWithComponentBundle), [new CrossgenAssembly(input)])
                    {
                        Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                        AdditionalArgs = ["--auxiliary-modules", AuxiliaryFileName, "--webcil-component-bundle", bundlePath],
                        MibcMethods = [new(input.AssemblyName, "Webcil.WasmWebcilModule", "FixupLeaf")],
                        OutputFileExtension = ".wasm",
                        Validate = reader => WasmR2RAssert.AssertAuxiliaryModule(reader, AuxiliaryFileName),
                    },
                ]));

            Assert.True(File.Exists(bundlePath), $"Component bundle not found: {bundlePath}");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsBrowserWasmTarget))]
    public void AuxiliaryModuleOverwritesExplicitOutputOnlyWhenEmitted()
    {
        const string PrimaryName = "primary image";
        const string AuxiliaryFileName = "cold methods.wasm";
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(AuxiliaryModuleOverwritesExplicitOutputOnlyWhenEmitted),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };
        List<string> auxiliaryArgs = [$"--auxiliary-modules:{AuxiliaryFileName}", "--wasm-debug-info=name,symbol-map", "--perfmap", "--perfmap-format-version", "1"];
        string? auxiliaryPath = null;
        byte[]? originalImage = null;
        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(AuxiliaryModuleOverwritesExplicitOutputOnlyWhenEmitted),
            [
                new(PrimaryName, [new CrossgenAssembly(input)])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    OutputFileExtension = ".wasm",
                    Validate = reader =>
                    {
                        auxiliaryPath = Path.Combine(Path.GetDirectoryName(reader.Filename)!, AuxiliaryFileName);
                        File.Copy(reader.Filename, auxiliaryPath);
                        originalImage = File.ReadAllBytes(auxiliaryPath);
                    },
                },
                new(PrimaryName, [new CrossgenAssembly(input)])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    AdditionalArgs = auxiliaryArgs,
                    OutputFileExtension = ".wasm",
                    Validate = reader =>
                    {
                        WasmR2RAssert.AssertPrimaryOnlyAuxiliaryMetadata(reader);
                        Assert.Equal(originalImage, File.ReadAllBytes(auxiliaryPath!));
                    },
                },
                new(PrimaryName, [new CrossgenAssembly(input)])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    AdditionalArgs = auxiliaryArgs,
                    MibcMethods = [new(input.AssemblyName, "Webcil.WasmWebcilModule", "FixupLeaf")],
                    OutputFileExtension = ".wasm",
                    Validate = reader =>
                    {
                        WasmR2RAssert.AssertAuxiliaryModule(reader, AuxiliaryFileName, checkSymbolMaps: true);
                        WasmR2RAssert.AssertAuxiliaryPerfMaps(reader, AuxiliaryFileName, "FixupLeaf", "AddIntegers");
                    },
                },
            ]));
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsBrowserWasmTarget))]
    public void AuxiliaryModulesRequiresFileName()
    {
        R2RCompilationResult result = new R2RDriver(_output).Compile(
            [TestPaths.SystemPrivateCoreLibPath, "--targetos", "browser", "--targetarch", "wasm", "--out", "primary.wasm", "--auxiliary-modules"]);
        Assert.False(result.Success);
        Assert.Contains("Required argument missing", result.StandardError);
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsBrowserWasmTarget))]
    [InlineData("", "without a directory path", "--composite")]
    [InlineData("cold/methods.wasm", "without a directory path", "--composite")]
    [InlineData(@"cold\methods.wasm", "without a directory path", "--composite")]
    [InlineData("/cold.wasm", "without a directory path", "--composite")]
    [InlineData("primary.wasm", "differs from the primary output name", "--composite")]
    [InlineData("PRIMARY.aux", "differs from the primary output name", "--composite")]
    [InlineData("cold.wasm", "requires --composite")]
    [InlineData("cold.wasm", "cannot be used with --single-file-compilation", "--composite", "--single-file-compilation", "--out-near-input")]
    public void AuxiliaryModulesRejectsIncompatibleArguments(string fileName, string expectedError, params string[] options)
    {
        R2RCompilationResult result = new R2RDriver(_output).Compile(
            [TestPaths.SystemPrivateCoreLibPath, "--targetos", "browser", "--targetarch", "wasm",
                "--out", Path.Combine("bin", "primary.wasm"), "--auxiliary-modules", fileName, .. options]);
        Assert.False(result.Success);
        Assert.Contains(expectedError, result.StandardError);
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsBrowserWasmTarget))]
    public void AuxiliaryPerfMapsCoverLeafOnlyCode()
    {
        const string AuxiliaryFileName = "leaf-methods.wasm";
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(AuxiliaryPerfMapsCoverLeafOnlyCode),
            SourceResourceNames = ["Webcil/PerfMapLeafMethods.cs"],
        };
        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(AuxiliaryPerfMapsCoverLeafOnlyCode),
            [
                new(nameof(AuxiliaryPerfMapsCoverLeafOnlyCode), [new CrossgenAssembly(input)])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    AdditionalArgs = ["--auxiliary-modules", AuxiliaryFileName, "--wasm-debug-info=name", "--perfmap", "--perfmap-format-version", "1"],
                    MibcMethods = [new(input.AssemblyName, "PerfMapLeafMethods", "AddOne")],
                    OutputFileExtension = ".wasm",
                    Validate = reader => WasmR2RAssert.AssertAuxiliaryPerfMaps(reader, AuxiliaryFileName, "AddOne", "AddTwo"),
                },
            ]));
    }

    /// <summary>
    /// The interpreter runs auxiliary methods until their module is activated, so
    /// --strip-il-bodies must keep their IL while still stripping primary-module methods.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsBrowserWasmTarget))]
    public void AuxiliaryModuleStripILBodiesPreservesAuxiliaryIL()
    {
        const string AuxiliaryFileName = "unstripped-methods.wasm";
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(AuxiliaryModuleStripILBodiesPreservesAuxiliaryIL),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };
        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(AuxiliaryModuleStripILBodiesPreservesAuxiliaryIL),
            [
                new(nameof(AuxiliaryModuleStripILBodiesPreservesAuxiliaryIL), [new CrossgenAssembly(input)])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize, Crossgen2Option.StripILBodies],
                    AdditionalArgs = ["--auxiliary-modules", AuxiliaryFileName],
                    MibcMethods = [new(input.AssemblyName, "Webcil.WasmWebcilModule", "FixupLeaf")],
                    OutputFileExtension = ".wasm",
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            WasmR2RAssert.AssertAuxiliaryModule(reader, AuxiliaryFileName);

            string componentFile = Path.Combine(
                Path.GetDirectoryName(reader.Filename)!,
                nameof(AuxiliaryModuleStripILBodiesPreservesAuxiliaryIL) + ".wasm");

            Assert.True(R2RAssert.MethodILIsStripped(componentFile, "WasmWebcilModule", "FixupLeaf", out string diag), diag);
            Assert.True(R2RAssert.MethodILIsPresent(componentFile, "WasmWebcilModule", "AddIntegers", out diag), diag);
        }
    }

    [Theory]
    [InlineData("--two-phase-compilation")]
    [InlineData("--deferred-wasm-calls")]
    public void ObsoleteCompilationOptionsAreRejected(string option)
    {
        R2RCompilationResult result = new R2RDriver(_output).Compile([option]);

        Assert.False(result.Success);
        Assert.Contains($"No files matching {option}", result.StandardError);
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public void DirectCalleesCoverRelocationPrecodeFixups(int parallelism, bool disableDeferredWasmCalls)
    {
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(DirectCalleesCoverRelocationPrecodeFixups),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(DirectCalleesCoverRelocationPrecodeFixups),
            [
                new(nameof(DirectCalleesCoverRelocationPrecodeFixups), [new CrossgenAssembly(input)])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    AdditionalArgs =
                    [
                        "--unrooted-input-file-paths", TestPaths.SystemPrivateCoreLibPath,
                        "--parallelism", parallelism.ToString(),
                        "--codegenopt", "JitNoInline=1",
                        .. disableDeferredWasmCalls ? new[] { "--disable-deferred-wasm-calls" } : Array.Empty<string>(),
                    ],
                    OutputFileExtension = ".wasm",
                    Validate = Validate,
                },
            ]));

        void Validate(ReadyToRunReader reader)
        {
            List<ReadyToRunMethod> methods = R2RAssert.GetAllMethods(reader);
            if (!disableDeferredWasmCalls)
            {
                ReadyToRunMethod caller = Assert.Single(methods,
                    method => method.SignatureString.Contains(".DeferredCallArgumentOrder(", StringComparison.Ordinal));
                ReadyToRunMethod callee = Assert.Single(methods,
                    method => method.SignatureString.Contains("+DeferredCallReceiver.Read(", StringComparison.Ordinal));
                WebcilImageReader webcilReader = Assert.IsType<WebcilImageReader>(reader.CompositeReader);
                WebcilImageReader.WasmFunctionInfo body = ResolveWasmBody(reader, webcilReader, caller);
                uint tableIndex = checked(reader.WasmMinFunctionTableIndex + (uint)callee.EntryPointRuntimeFunctionId);
                int functionIndex = webcilReader.GetFunctionIndexFromTableIndex(tableIndex);
                Assert.True(functionIndex >= 0);
                Span<byte> pattern = stackalloc byte[12];
                int length = 0;
                pattern[length++] = 0x41; // i32.const
                length += DwarfHelper.WriteSLEB128(pattern[length..],
                    checked(-(callee.EntryPointRuntimeFunctionId * 2 + 1)));
                pattern[length++] = 0x10; // call
                length += DwarfHelper.WriteULEB128(pattern[length..], (uint)functionIndex);
                Assert.True(body.Image.AsSpan(body.InstructionOffset, body.InstructionLength).IndexOf(pattern[..length]) >= 0,
                    "The deferred call must generate its frame identity after argument evaluation and the receiver null check.");
            }

            foreach (string name in new[]
            {
                "FixupLeaf", "FixupMiddle", "FixupOuter", "FixupAtDepthLimit", "FixupBeyondDepthLimit", "UncoveredFixup",
            })
            {
                ReadyToRunMethod method = Assert.Single(methods,
                    method => method.SignatureString.Contains($".{name}(", StringComparison.Ordinal));
                IReadOnlyList<FixupCell> fixups = method.Fixups ?? Array.Empty<FixupCell>();
                if (!disableDeferredWasmCalls && (name is "FixupMiddle" or "FixupOuter" or "FixupAtDepthLimit"))
                {
                    Assert.DoesNotContain(fixups, fixup => fixup.Signature.FixupKind == ReadyToRunFixupKind.StringHandle);
                    Assert.Contains(fixups, fixup => fixup.Signature.FixupKind == ReadyToRunFixupKind.MethodEntry_ReadyToRun);
                }
                else
                {
                    Assert.Single(fixups, fixup => fixup.Signature.FixupKind == ReadyToRunFixupKind.StringHandle);
                }
                if (disableDeferredWasmCalls || name == "FixupBeyondDepthLimit")
                {
                    Assert.DoesNotContain(fixups, fixup => fixup.Signature.FixupKind == ReadyToRunFixupKind.MethodEntry_ReadyToRun);
                }
            }

            foreach (string name in new[] { "HotFixupLeaf", "UnoptimizedFixupLeaf", "HotFixupCaller", "UnoptimizedFixupCaller" })
            {
                ReadyToRunMethod method = Assert.Single(methods,
                    method => method.SignatureString.Contains($".{name}(", StringComparison.Ordinal));
                IReadOnlyList<FixupCell> fixups = method.Fixups ?? Array.Empty<FixupCell>();
                if (!disableDeferredWasmCalls && name.EndsWith("Caller", StringComparison.Ordinal))
                {
                    Assert.Contains(fixups, fixup => fixup.Signature.FixupKind == ReadyToRunFixupKind.MethodEntry_ReadyToRun);
                }
                else
                {
                    Assert.DoesNotContain(fixups, fixup => fixup.Signature.FixupKind == ReadyToRunFixupKind.MethodEntry_ReadyToRun);
                }
            }

            foreach ((string name, bool direct) in new[]
            {
                ("CollectionDepthExemptCaller", true),
                ("EnumerableDepthExemptCaller", true),
                ("InheritedEnumerableDepthExemptCaller", true),
                ("EnumeratorDepthExemptCaller", true),
                ("ColdCollectionDepthExemptCaller", false),
                ("UnoptimizedCollectionDepthExemptCaller", false),
            })
            {
                ReadyToRunMethod method = Assert.Single(methods,
                    method => method.SignatureString.Contains($".{name}(", StringComparison.Ordinal));
                IReadOnlyList<FixupCell> fixups = method.Fixups ?? Array.Empty<FixupCell>();
                if (direct && !disableDeferredWasmCalls)
                {
                    Assert.Contains(fixups, fixup => fixup.Signature.FixupKind == ReadyToRunFixupKind.MethodEntry_ReadyToRun);
                    Assert.DoesNotContain(fixups, fixup => fixup.Signature.FixupKind == ReadyToRunFixupKind.StringHandle);
                }
                else
                {
                    Assert.DoesNotContain(fixups, fixup => fixup.Signature.FixupKind == ReadyToRunFixupKind.MethodEntry_ReadyToRun);
                    Assert.Single(fixups, fixup => fixup.Signature.FixupKind == ReadyToRunFixupKind.StringHandle);
                }
            }
        }
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    [InlineData(false)]
    [InlineData(true)]
    public void StartupEagerMethodsHaveNoPrecodeFixups(bool rootCoreLib)
    {
        List<string> additionalArgs = rootCoreLib
            ? [TestPaths.SystemPrivateCoreLibPath, "--parallelism", "2", "--codegenopt", "JitNoInline=1"]
            : ["--unrooted-input-file-paths", TestPaths.SystemPrivateCoreLibPath, "--parallelism", "2",
                "--codegenopt", "JitNoInline=1"];
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(StartupEagerMethodsHaveNoPrecodeFixups),
            SourceResourceNames = ["ManagedHelpers/HelperCalls.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(StartupEagerMethodsHaveNoPrecodeFixups),
            [
                new(nameof(StartupEagerMethodsHaveNoPrecodeFixups), [new CrossgenAssembly(input)])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    AdditionalArgs = additionalArgs,
                    OutputFileExtension = ".wasm",
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            List<ReadyToRunMethod> methods = R2RAssert.GetAllMethods(reader);
            foreach (string name in new[]
            {
                "System.AppContext.Setup",
                "System.Environment.InitializeCommandLineArgs",
                "System.Environment.CallEntryPoint",
                "System.StartupHookProvider.ManagedStartup",
                "System.Diagnostics.Tracing.EventSource.InitializeDefaultEventSources",
            })
            {
                ReadyToRunMethod method = Assert.Single(methods, method =>
                    method.SignatureString.Contains($"{name}(", StringComparison.Ordinal) &&
                    method.SignatureString.Contains("Exception*", StringComparison.Ordinal));
                Assert.Empty(method.Fixups ?? Array.Empty<FixupCell>());
            }

            ReadyToRunMethod arrayHelper = Assert.Single(methods,
                method => method.SignatureString.Contains("System.Array.Ctor(", StringComparison.Ordinal) &&
                    !method.SignatureString.Contains("ObjectHandleOnStack", StringComparison.Ordinal));
            Assert.Empty(arrayHelper.Fixups ?? Array.Empty<FixupCell>());

            SignatureFormattingOptions formattingOptions = new();
            HashSet<string> compiledSignatures = new(methods.Select(method => method.SignatureString));
            List<string> eagerSpanConstructors = new();
            bool foundExternalSignature = false;
            foreach (ReadyToRunImportSection section in reader.ImportSections)
            {
                foreach (ReadyToRunImportSection.ImportSectionEntry entry in section.Entries)
                {
                    if (entry.Signature?.ToString(formattingOptions).Contains("ExternalElement", StringComparison.Ordinal) == true)
                    {
                        foundExternalSignature = true;
                        Assert.Equal(ReadyToRunImportSectionFlags.None, section.Flags & ReadyToRunImportSectionFlags.Eager);
                    }
                }
                if ((section.Flags & ReadyToRunImportSectionFlags.Eager) == 0)
                {
                    continue;
                }

                foreach (ReadyToRunImportSection.ImportSectionEntry entry in section.Entries)
                {
                    if (entry.Signature?.FixupKind == ReadyToRunFixupKind.MethodEntry_ReadyToRun)
                    {
                        string signature = entry.Signature.ToString(formattingOptions);
                        if (signature.Contains("System.ReadOnlySpan`1", StringComparison.Ordinal) &&
                            signature.Contains("..ctor(void*, int)", StringComparison.Ordinal))
                        {
                            eagerSpanConstructors.Add(
                                signature[..signature.LastIndexOf(" (METHOD_ENTRY_READYTORUN)", StringComparison.Ordinal)]);
                        }
                    }
                }
            }
            Assert.True(foundExternalSignature);
            Assert.NotEmpty(eagerSpanConstructors);
            Assert.All(eagerSpanConstructors, signature =>
                Assert.True(compiledSignatures.Contains(signature),
                    $"Eager entry must identify a compiled method: {signature}"));

            foreach ((string caller, string callee, bool direct) in new[]
            {
                ("EagerDepthLeaf", "System.ArgumentException..ctor", true),
                ("EagerDepthMiddle", "HelperCalls.EagerDepthLeaf", true),
                ("EagerDepthOuter", "HelperCalls.EagerDepthMiddle", true),
                ("EagerDepthAtLimit", "HelperCalls.EagerDepthOuter", true),
                ("EagerDepthBeyondLimit", "HelperCalls.EagerDepthAtLimit", false),
                ("Crc32C", "System.Numerics.BitOperations.Crc32C", true),
            })
            {
                ReadyToRunMethod method = Assert.Single(methods,
                    method => method.SignatureString.Contains($"HelperCalls.{caller}(", StringComparison.Ordinal));
                bool hasDirectFixup = (method.Fixups ?? Array.Empty<FixupCell>()).Any(fixup =>
                    fixup.Signature.FixupKind == ReadyToRunFixupKind.MethodEntry_ReadyToRun &&
                    fixup.Signature.ToString(formattingOptions).Contains($"{callee}(", StringComparison.Ordinal));
                if (caller == "EagerDepthLeaf")
                {
                    // The target's entry is module-eager, so it is absent from the caller's precode.
                    Assert.False(hasDirectFixup);
                    Assert.DoesNotContain(method.Fixups ?? Array.Empty<FixupCell>(), fixup =>
                        fixup.Signature.ToString(formattingOptions).Contains($"{callee}(", StringComparison.Ordinal));
                    Assert.Contains(reader.ImportSections, section =>
                        (section.Flags & ReadyToRunImportSectionFlags.Eager) != 0 &&
                        section.Entries.Any(entry => entry.Signature?.FixupKind == ReadyToRunFixupKind.MethodEntry_ReadyToRun &&
                            entry.Signature.ToString(formattingOptions).Contains($"{callee}(", StringComparison.Ordinal)));
                }
                else
                {
                    Assert.Equal(direct, hasDirectFixup);
                }
            }

            List<ReadyToRunImportSection> argumentExceptionSections = new();
            foreach (ReadyToRunImportSection section in reader.ImportSections)
            {
                foreach (ReadyToRunImportSection.ImportSectionEntry entry in section.Entries)
                {
                    if (entry.Signature?.FixupKind == ReadyToRunFixupKind.TypeHandle &&
                        entry.Signature.ToString(formattingOptions).Contains("System.ArgumentException ", StringComparison.Ordinal))
                    {
                        argumentExceptionSections.Add(section);
                    }
                }
            }

            ReadyToRunImportSection argumentExceptionSection = Assert.Single(argumentExceptionSections);
            Assert.Equal(ReadyToRunImportSectionFlags.Eager,
                argumentExceptionSection.Flags & ReadyToRunImportSectionFlags.Eager);
            Assert.Contains(reader.ImportSections, section =>
                section.Type == ReadyToRunImportSectionType.StringHandle &&
                (section.Flags & ReadyToRunImportSectionFlags.Eager) != 0 &&
                section.Entries.Count > 0);

            WebcilImageReader webcilReader = Assert.IsType<WebcilImageReader>(reader.CompositeReader);
            foreach ((string name, byte opcode) in new[]
            {
                ("uint", (byte)0x68),
                ("ulong", (byte)0x7A),
            })
            {
                ReadyToRunMethod method = Assert.Single(methods,
                    method => method.SignatureString.Contains(
                        $"HelperCalls.TrailingZeroCount{(name == "uint" ? "32" : "64")}(", StringComparison.Ordinal));
                WebcilImageReader.WasmFunctionInfo body = ResolveWasmBody(reader, webcilReader, method);
                Assert.True(body.Image.AsSpan().Slice(body.InstructionOffset, body.InstructionLength)
                    .IndexOf(new byte[] { 0x20, 0x01, opcode }) >= 0,
                    $"TrailingZeroCount({name}) must use the Wasm intrinsic, not call its standalone fallback body.");
            }
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void TypeTokensOnlyRequireFixupsWhenReferencedByCode(bool composite, bool optimize)
    {
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(TypeTokensOnlyRequireFixupsWhenReferencedByCode),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };
        List<Crossgen2Option> options = new();
        if (composite)
            options.Add(Crossgen2Option.Composite);
        if (optimize)
            options.Add(Crossgen2Option.Optimize);

        List<string> additionalArgs = new();
        if (!optimize)
            additionalArgs.Add("--optimize-disabled");

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(TypeTokensOnlyRequireFixupsWhenReferencedByCode),
            [
                new(nameof(TypeTokensOnlyRequireFixupsWhenReferencedByCode), [new CrossgenAssembly(input)])
                {
                    Options = options,
                    AdditionalArgs = additionalArgs,
                    OutputFileExtension = TestPaths.IsWasmTarget ? ".wasm" : ".dll",
                    Validate = Validate,
                },
            ]));

        void Validate(ReadyToRunReader reader)
        {
            List<ReadyToRunMethod> methods = R2RAssert.GetAllMethods(reader);
            foreach (string name in new[] { "FoldTypeTokenEquality", "FoldTypeTokenInequality" })
            {
                ReadyToRunMethod method = Assert.Single(methods,
                    method => method.SignatureString.Contains($".{name}(", StringComparison.Ordinal));
                if (optimize)
                {
                    Assert.DoesNotContain(method.Fixups ?? Array.Empty<FixupCell>(),
                        fixup => fixup.Signature.FixupKind == ReadyToRunFixupKind.TypeHandle);
                }
            }

            foreach (string name in new[] { "ReadTypeToken", "ReadTypeTokenHandle", "ReadConstructedTypeToken" })
            {
                ReadyToRunMethod method = Assert.Single(methods,
                    method => method.SignatureString.Contains($".{name}(", StringComparison.Ordinal));
                string expectedType = name == "ReadConstructedTypeToken"
                    ? "Webcil.WasmWebcilModule+LdtokenHolder`1"
                    : "Webcil.WasmWebcilModule+LdtokenType";
                SignatureFormattingOptions formatting = new();
                Assert.Contains(method.Fixups ?? Array.Empty<FixupCell>(),
                    fixup => fixup.Signature.FixupKind == ReadyToRunFixupKind.TypeHandle &&
                        fixup.Signature.ToString(formatting).Contains(expectedType, StringComparison.Ordinal));
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImportSignaturesContainGCRefMaps(bool composite)
    {
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(ImportSignaturesContainGCRefMaps),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(ImportSignaturesContainGCRefMaps),
            [
                new(nameof(ImportSignaturesContainGCRefMaps), [new CrossgenAssembly(input)])
                {
                    Options = composite ? [Crossgen2Option.Composite] : [],
                    OutputFileExtension = TestPaths.IsWasmTarget ? ".wasm" : ".dll",
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            Assert.DoesNotContain(reader.ImportSections, section =>
                (section.Flags & ReadyToRunImportSectionFlags.Eager) != 0 && section.Entries.Count == 0);

            int mapCount = 0;
            int multiByteMapCount = 0;
            foreach (ReadyToRunImportSection section in reader.ImportSections)
            {
                bool hasMaps = (section.Flags & ReadyToRunImportSectionFlags.GCRefMap) != 0;
                if (section.Type == ReadyToRunImportSectionType.StubDispatch)
                    Assert.True(hasMaps);
                else if ((section.Flags & ReadyToRunImportSectionFlags.PCode) == 0)
                    Assert.False(hasMaps);
                Assert.Equal(0, section.AuxiliaryDataRVA);
                foreach (ReadyToRunImportSection.ImportSectionEntry entry in section.Entries)
                {
                    int start = reader.GetOffset((int)entry.SignatureRVA);
                    int signature = entry.GetSignatureOffset(reader);
                    if (hasMaps)
                    {
                        Assert.True(entry.GCRefMapSize > 0);
                        for (int offset = start; offset < signature - 1; offset++)
                        {
                            Assert.NotEqual(0, reader.Image[offset] & 0x80);
                        }
                        Assert.Equal(0, reader.Image[signature - 1] & 0x80);
                        mapCount++;
                        if (entry.GCRefMapSize > 1)
                            multiByteMapCount++;
                    }
                    else
                    {
                        Assert.Equal(0, entry.GCRefMapSize);
                        Assert.Null(entry.GCRefMap);
                    }
                    Assert.Equal((byte)entry.Signature.FixupKind, (byte)(reader.Image[signature] & 0x7f));
                }
            }
            Assert.True(mapCount > 0);
            Assert.True(multiByteMapCount > 0);
        }
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void DelegateCtorMapsCheckSignatureLayouts()
    {
        CompiledAssembly dependency = new()
        {
            AssemblyName = "DelegateLayoutDependency",
            SourceResourceNames = ["Webcil/WasmDelegateConstructors.cs"],
        };
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(DelegateCtorMapsCheckSignatureLayouts),
            SourceResourceNames = ["DelegateCtor/LayoutChecks.cs"],
            References = [dependency],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(DelegateCtorMapsCheckSignatureLayouts),
            [
                new(nameof(DelegateCtorMapsCheckSignatureLayouts),
                    [new CrossgenAssembly(input), new CrossgenAssembly(dependency) { Kind = Crossgen2InputKind.Reference }])
                {
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            List<ReadyToRunMethod> methods = R2RAssert.GetAllMethods(reader);
            SignatureFormattingOptions formatting = new();
            foreach ((string name, bool needsCheck) in new[]
            {
                ("CreateParameter", true),
                ("CreateReturn", true),
                ("CreateByRef", false),
            })
            {
                ReadyToRunMethod method = Assert.Single(methods,
                    method => method.SignatureString.Contains($".{name}(", StringComparison.Ordinal));
                IEnumerable<FixupCell> checks = (method.Fixups ?? Array.Empty<FixupCell>())
                    .Where(fixup => fixup.Signature.FixupKind == ReadyToRunFixupKind.Check_TypeLayout &&
                        fixup.Signature.ToString(formatting).Contains("Webcil.WasmDelegateResult", StringComparison.Ordinal));
                if (needsCheck)
                    Assert.Single(checks);
                else
                    Assert.Empty(checks);
            }

            List<ReadyToRunImportSection.ImportSectionEntry> entries = reader.ImportSections
                .SelectMany(section => section.Entries)
                .ToList();
            foreach (string target in new[] { "ParameterTarget", "ReturnTarget", "ByRefTarget" })
            {
                ReadyToRunImportSection.ImportSectionEntry entry = Assert.Single(entries, entry =>
                    entry.Signature.FixupKind == ReadyToRunFixupKind.DelegateCtor &&
                    entry.Signature.ToString(formatting).Contains(target, StringComparison.Ordinal));
                Assert.True(entry.GCRefMapSize > 0);
            }

            ReadyToRunImportSection.ImportSectionEntry genericTarget = Assert.Single(entries, entry =>
                entry.Signature.FixupKind == ReadyToRunFixupKind.DelegateCtor &&
                entry.Signature.ToString(formatting).Contains("GenericTarget", StringComparison.Ordinal));
            Assert.Equal(0, genericTarget.GCRefMapSize);
            Assert.Null(genericTarget.GCRefMap);
        }
    }

    /// <summary>
    /// A constrained call resolved at compile time to a shared in-bubble method body is imported by that
    /// method's own token. The exact constrained owner is not encoded, so decoding the import doesn't
    /// load the constrained type's instantiation arguments. The exact instantiation still reaches the
    /// shared body through its generic dictionary import. Targets whose exact instantiation is outside
    /// the version bubble keep their exact instantiation.
    /// </summary>
    [Fact]
    public void ResolvedConstrainedCallImportsOmitConstrainedType()
        => RunResolvedConstrainedCallTest(nameof(ResolvedConstrainedCallImportsOmitConstrainedType), deferredWasmCalls: false);

    /// <summary>
    /// Compiling CoreLib into the same composite image enables deferred Wasm direct calls, whose readiness fixups
    /// are <c>MethodEntry_ReadyToRun</c> imports. Those must also omit the constrained type.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    public void ResolvedConstrainedCallDeferredWasmImportsOmitConstrainedType()
        => RunResolvedConstrainedCallTest(nameof(ResolvedConstrainedCallDeferredWasmImportsOmitConstrainedType), deferredWasmCalls: true);

    private void RunResolvedConstrainedCallTest(string testName, bool deferredWasmCalls)
    {
        CompiledAssembly external = new()
        {
            AssemblyName = testName + "External",
            SourceResourceNames = ["ConstrainedCalls/ExternalTypes.cs"],
        };
        CompiledAssembly input = new()
        {
            AssemblyName = testName,
            SourceResourceNames = ["ConstrainedCalls/ResolvedConstrainedCall.cs"],
            References = [external],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            testName,
            [
                new(testName,
                    [new CrossgenAssembly(input), new CrossgenAssembly(external) { Kind = Crossgen2InputKind.Reference }])
                {
                    Options = deferredWasmCalls ? [Crossgen2Option.Composite, Crossgen2Option.Optimize] : [Crossgen2Option.Optimize],
                    AdditionalArgs = deferredWasmCalls
                        ? ["--unrooted-input-file-paths", TestPaths.SystemPrivateCoreLibPath, "--codegenopt", "JitNoInline=1"]
                        : ["--codegenopt", "JitNoInline=1"],
                    OutputFileExtension = TestPaths.IsWasmTarget ? ".wasm" : ".dll",
                    Validate = reader => Validate(reader, deferredWasmCalls),
                },
            ]));

        void Validate(ReadyToRunReader reader, bool deferredWasmCalls)
        {
            const string ExternalValueEnumerator = "ConstrainedCalls.Enumerator`1<ConstrainedCalls.External.ExternalValue>";
            SignatureFormattingOptions formatting = new();
            bool foundEnumeratorDispose = false;
            bool foundNoInliningEnumeratorDispose = false;
            bool foundGenericMethodDictionary = false;
            bool foundExternalGenericMethodDictionary = false;
            bool foundExternalValueEnumeratorDispose = false;
            bool foundMarkerEnumeratorDictionary = false;
            bool foundExternalMarkerEnumeratorDictionary = false;
            bool foundReadinessEnumeratorDispose = false;
            bool foundOrdinaryNoInliningEnumeratorDispose = false;
            bool foundReadinessQueueEnumeratorDispose = false;
            bool foundCoreLibKeyValuePairToString = false;
            foreach (ReadyToRunImportSection section in reader.ImportSections)
            {
                foreach (ReadyToRunImportSection.ImportSectionEntry entry in section.Entries)
                {
                    if (entry.Signature is not { } entrySignature)
                    {
                        continue;
                    }

                    string signature = entrySignature.ToString(formatting);
                    if (entrySignature.FixupKind == ReadyToRunFixupKind.TypeDictionary)
                    {
                        // The shared Enumerator`1<__Canon>.Dispose body gets its exact instantiation from here.
                        foundMarkerEnumeratorDictionary |= signature.Contains("ConstrainedCalls.Enumerator`1<ConstrainedCalls.Marker>", StringComparison.Ordinal);
                        foundExternalMarkerEnumeratorDictionary |= signature.Contains("ConstrainedCalls.Enumerator`1<ConstrainedCalls.External.ExternalMarker>", StringComparison.Ordinal);
                        continue;
                    }

                    bool isMethodEntry = entrySignature.FixupKind is ReadyToRunFixupKind.MethodEntry
                        or ReadyToRunFixupKind.MethodEntry_DefToken
                        or ReadyToRunFixupKind.MethodEntry_RefToken
                        or ReadyToRunFixupKind.MethodEntry_ReadyToRun;
                    if (!isMethodEntry && entrySignature.FixupKind != ReadyToRunFixupKind.MethodDictionary)
                    {
                        continue;
                    }

                    bool isCoreLibQueueEnumeratorDispose = isMethodEntry
                        && signature.Contains("System.Collections.Generic.Queue`1", StringComparison.Ordinal)
                        && signature.Contains("Dispose", StringComparison.Ordinal);
                    bool isCoreLibKeyValuePairToString = isMethodEntry
                        && signature.Contains("System.Collections.Generic.KeyValuePair`2", StringComparison.Ordinal)
                        && signature.Contains("ToString", StringComparison.Ordinal);
                    if (isCoreLibQueueEnumeratorDispose || isCoreLibKeyValuePairToString)
                    {
                        // CoreLib is only in the version bubble when it is compiled into the composite image. There, an
                        // eager readiness fixup naming Marker would load this assembly while CoreLib is still loading.
                        if (deferredWasmCalls)
                        {
                            bool isCoreLibReadinessFixup = entrySignature.FixupKind == ReadyToRunFixupKind.MethodEntry_ReadyToRun;
                            foundReadinessQueueEnumeratorDispose |= isCoreLibQueueEnumeratorDispose && isCoreLibReadinessFixup;
                            foundCoreLibKeyValuePairToString |= isCoreLibKeyValuePairToString;
                            Assert.DoesNotContain("Marker", signature, StringComparison.Ordinal);
                            Assert.DoesNotContain(" @ ", signature, StringComparison.Ordinal);
                        }

                        continue;
                    }

                    bool isEnumeratorDispose = isMethodEntry
                        && signature.Contains("ConstrainedCalls.Enumerator`1", StringComparison.Ordinal)
                        && signature.Contains("Dispose", StringComparison.Ordinal);
                    bool isNoInliningEnumeratorDispose = isMethodEntry
                        && signature.Contains("ConstrainedCalls.NoInliningEnumerator`1", StringComparison.Ordinal)
                        && signature.Contains("Dispose", StringComparison.Ordinal);
                    bool isGenericMethodDictionary = !isMethodEntry
                        && signature.Contains("ConstrainedCalls.GenericMethodStruct", StringComparison.Ordinal)
                        && signature.Contains("Invoke", StringComparison.Ordinal);

                    if (isEnumeratorDispose && signature.Contains(ExternalValueEnumerator, StringComparison.Ordinal))
                    {
                        // Enumerator`1<ExternalValue>.Dispose isn't shared and its exact instantiation is outside
                        // the version bubble, so the import must still name that exact instantiation.
                        foundExternalValueEnumeratorDispose = true;
                        continue;
                    }

                    if (isGenericMethodDictionary && signature.Contains("ConstrainedCalls.External.ExternalMarker", StringComparison.Ordinal))
                    {
                        // The dictionary for GenericMethodStruct.Invoke<ExternalMarker> must name the exact method
                        // instantiation, which is outside the version bubble.
                        foundExternalGenericMethodDictionary = true;
                        continue;
                    }

                    if (!isEnumeratorDispose && !isNoInliningEnumeratorDispose && !isGenericMethodDictionary)
                    {
                        continue;
                    }

                    foundEnumeratorDispose |= isEnumeratorDispose;
                    foundNoInliningEnumeratorDispose |= isNoInliningEnumeratorDispose;
                    foundGenericMethodDictionary |= isGenericMethodDictionary;
                    bool isReadinessFixup = entrySignature.FixupKind == ReadyToRunFixupKind.MethodEntry_ReadyToRun;
                    foundReadinessEnumeratorDispose |= isEnumeratorDispose && isReadinessFixup;
                    foundOrdinaryNoInliningEnumeratorDispose |= isNoInliningEnumeratorDispose && !isReadinessFixup;
                    Assert.DoesNotContain("Marker", signature, StringComparison.Ordinal);
                    Assert.DoesNotContain(" @ ", signature, StringComparison.Ordinal);
                }
            }

            Assert.True(foundEnumeratorDispose, "Expected a MethodEntry import for Enumerator`1.Dispose");
            Assert.True(foundNoInliningEnumeratorDispose, "Expected a MethodEntry import for NoInliningEnumerator`1.Dispose");
            Assert.True(foundGenericMethodDictionary, "Expected a MethodDictionary import for GenericMethodStruct.Invoke");
            Assert.True(foundExternalGenericMethodDictionary, "Expected a MethodDictionary import for GenericMethodStruct.Invoke<ExternalMarker>");
            Assert.True(foundExternalValueEnumeratorDispose, "Expected a MethodEntry import for Enumerator`1<ExternalValue>.Dispose");
            Assert.True(foundMarkerEnumeratorDictionary, "Expected a TypeDictionary import for Enumerator`1<Marker>");
            Assert.True(foundExternalMarkerEnumeratorDictionary, "Expected a TypeDictionary import for Enumerator`1<ExternalMarker>");
            if (deferredWasmCalls)
            {
                // The deferred direct call to Enumerator`1.Dispose gets a readiness fixup, while the
                // NoInlining control keeps an ordinary indirect-call import.
                Assert.True(foundReadinessEnumeratorDispose, "Expected a MethodEntry_ReadyToRun import for Enumerator`1.Dispose");
                Assert.True(foundOrdinaryNoInliningEnumeratorDispose, "Expected an ordinary MethodEntry import for NoInliningEnumerator`1.Dispose");
                Assert.True(foundReadinessQueueEnumeratorDispose, "Expected a MethodEntry_ReadyToRun import for Queue`1.Enumerator.Dispose");
                Assert.True(foundCoreLibKeyValuePairToString, "Expected a MethodEntry import for KeyValuePair`2.ToString");
            }
        }
    }

    /// <summary>
    /// An awaited constrained call in a runtime-async method resolves to the async variant of the shared
    /// method body. The import names that variant by its primary method's token and omits the constrained type.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void ResolvedConstrainedAsyncCallImportsOmitConstrainedType()
    {
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(ResolvedConstrainedAsyncCallImportsOmitConstrainedType),
            SourceResourceNames = ["ConstrainedCalls/ResolvedConstrainedAsyncCall.cs"],
            Features = { RuntimeAsyncFeature },
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(ResolvedConstrainedAsyncCallImportsOmitConstrainedType),
            [
                new(nameof(ResolvedConstrainedAsyncCallImportsOmitConstrainedType), [new CrossgenAssembly(input)])
                {
                    Options = [Crossgen2Option.Optimize],
                    AdditionalArgs = ["--codegenopt", "JitNoInline=1"],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            SignatureFormattingOptions formatting = new();
            bool foundAsyncDisposeAsync = false;
            foreach (ReadyToRunImportSection section in reader.ImportSections)
            {
                foreach (ReadyToRunImportSection.ImportSectionEntry entry in section.Entries)
                {
                    if (entry.Signature is not { FixupKind: ReadyToRunFixupKind.MethodEntry } entrySignature)
                    {
                        continue;
                    }

                    string signature = entrySignature.ToString(formatting);
                    if (!signature.Contains("[ASYNC]", StringComparison.Ordinal)
                        || !signature.Contains("ConstrainedCalls.ExplicitAsyncDisposable`1", StringComparison.Ordinal)
                        || !signature.Contains("DisposeAsync", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    foundAsyncDisposeAsync = true;
                    Assert.DoesNotContain("AsyncMarker", signature, StringComparison.Ordinal);
                    Assert.DoesNotContain(" @ ", signature, StringComparison.Ordinal);
                }
            }

            Assert.True(foundAsyncDisposeAsync, "Expected an [ASYNC] MethodEntry import for ExplicitAsyncDisposable`1.DisposeAsync");
        }
    }

    [Fact]
    public void CallSignaturesDoNotRequireTypeHandleFixups()
    {
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(CallSignaturesDoNotRequireTypeHandleFixups),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(CallSignaturesDoNotRequireTypeHandleFixups),
            [
                new(nameof(CallSignaturesDoNotRequireTypeHandleFixups), [new CrossgenAssembly(input)])
                {
                    OutputFileExtension = TestPaths.IsWasmTarget ? ".wasm" : ".dll",
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            Assert.True(R2RAssert.HasCompiledMethod(reader, "Webcil.WasmWebcilModule", "CallSignatureOnlyValue",
                out string diagnostic), diagnostic);

            SignatureFormattingOptions formattingOptions = new();
            foreach (ReadyToRunImportSection section in reader.ImportSections)
            {
                foreach (ReadyToRunImportSection.ImportSectionEntry entry in section.Entries)
                {
                    if (entry.Signature?.FixupKind == ReadyToRunFixupKind.TypeHandle)
                    {
                        Assert.DoesNotContain("SignatureOnlyValue", entry.Signature.ToString(formattingOptions));
                    }
                }
            }
        }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void IntrinsicTypeHandlesAreModuleEager(bool composite, bool optimize, bool includeCoreLib)
    {
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(IntrinsicTypeHandlesAreModuleEager),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };
        List<Crossgen2Option> options = new();
        if (composite)
            options.Add(Crossgen2Option.Composite);
        if (optimize)
            options.Add(Crossgen2Option.Optimize);

        List<string> additionalArgs = new();
        if (!optimize)
            additionalArgs.Add("--optimize-disabled");
        if (includeCoreLib)
            additionalArgs.AddRange(["--unrooted-input-file-paths", TestPaths.SystemPrivateCoreLibPath]);

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(IntrinsicTypeHandlesAreModuleEager),
            [
                new(nameof(IntrinsicTypeHandlesAreModuleEager), [new CrossgenAssembly(input)])
                {
                    Options = options,
                    AdditionalArgs = additionalArgs,
                    OutputFileExtension = TestPaths.IsWasmTarget ? ".wasm" : ".dll",
                    Validate = Validate,
                },
            ]));

        void Validate(ReadyToRunReader reader)
        {
            string[] types =
            [
                "void", "bool", "char", "sbyte", "byte", "short", "ushort", "int", "uint",
                "long", "ulong", "float", "double", "IntPtr", "UIntPtr", "string", "object",
                "typedbyref",
            ];
            string[] arrayTypes =
            [
                "bool[]", "int[]", "string[]", "UIntPtr[]",
            ];
            string[] lazyArrayTypes =
            [
                "int[...,...]", "int[][]", "object[...,...,...]", "int[][...,...]",
                "int[...,...][]",
            ];
            string[] tokenDependentTypes =
            [
                "Webcil.WasmWebcilModule+GenericTokenValue",
                "Webcil.WasmWebcilModule+LdtokenType",
                "System.DayOfWeek", "System.Decimal", "System.Half", "System.Nullable`1<int>",
                "Webcil.WasmWebcilModule+LdtokenHolder`1<int>",
                "Webcil.WasmWebcilModule+LdtokenType[]",
                "Webcil.WasmWebcilModule+GenericTokenValue[][...,...]",
            ];
            SignatureFormattingOptions formatting = new();

            List<ReadyToRunMethod> methods = R2RAssert.GetAllMethods(reader);
            ReadyToRunMethod intrinsic = Assert.Single(methods,
                method => method.SignatureString.Contains(".ReadIntrinsicTypeToken(", StringComparison.Ordinal));
            ReadyToRunMethod intrinsicArray = Assert.Single(methods,
                method => method.SignatureString.Contains(".ReadIntrinsicArrayTypeToken(", StringComparison.Ordinal));
            ReadyToRunMethod tokenDependent = Assert.Single(methods,
                method => method.SignatureString.Contains(".ReadTokenDependentTypeToken(", StringComparison.Ordinal));

            foreach (string type in types)
            {
                ValidateTypeHandle(type, intrinsic, eager: true);
            }
            foreach (string type in arrayTypes)
            {
                ValidateTypeHandle(type, intrinsicArray, eager: includeCoreLib);
            }
            foreach (string type in lazyArrayTypes)
            {
                ValidateTypeHandle(type, intrinsicArray, eager: false);
            }
            foreach (string type in tokenDependentTypes)
            {
                bool startupEager = TestPaths.IsWasmTarget && composite && optimize && includeCoreLib &&
                    type is "System.Decimal";
                ValidateTypeHandle(type, tokenDependent, eager: startupEager);
            }

            void ValidateTypeHandle(string type, ReadyToRunMethod method, bool eager)
            {
                ReadyToRunImportSection section = Assert.Single(reader.ImportSections,
                    section => section.Entries.Any(entry =>
                        entry.Signature?.FixupKind == ReadyToRunFixupKind.TypeHandle &&
                        entry.Signature.ToString(formatting) == $"{type} (TYPE_HANDLE)"));
                Assert.Equal((type, eager ? ReadyToRunImportSectionFlags.Eager : (ReadyToRunImportSectionFlags)0),
                    (type, section.Flags & ReadyToRunImportSectionFlags.Eager));
                Assert.Single(section.Entries, entry =>
                    entry.Signature?.FixupKind == ReadyToRunFixupKind.TypeHandle &&
                    entry.Signature.ToString(formatting) == $"{type} (TYPE_HANDLE)");
                Assert.Equal(eager ? 0 : 1, (method.Fixups ?? Array.Empty<FixupCell>()).Count(fixup =>
                    fixup.Signature.FixupKind == ReadyToRunFixupKind.TypeHandle &&
                    fixup.Signature.ToString(formatting) == $"{type} (TYPE_HANDLE)"));
            }
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void StaticFieldIntrinsicsDoNotRequireStaticBaseFixups(bool composite, bool optimize)
    {
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(StaticFieldIntrinsicsDoNotRequireStaticBaseFixups),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };
        List<Crossgen2Option> options = new();
        if (composite)
            options.Add(Crossgen2Option.Composite);
        if (optimize)
            options.Add(Crossgen2Option.Optimize);

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(StaticFieldIntrinsicsDoNotRequireStaticBaseFixups),
            [
                new(nameof(StaticFieldIntrinsicsDoNotRequireStaticBaseFixups), [new CrossgenAssembly(input)])
                {
                    Options = options,
                    OutputFileExtension = TestPaths.IsWasmTarget ? ".wasm" : ".dll",
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            List<ReadyToRunMethod> methods = R2RAssert.GetAllMethods(reader);
            SignatureFormattingOptions formatting = new();
            foreach ((string suffix, string declaringType) in new[]
            {
                ("IntPtrZero", "IntPtr"),
                ("UIntPtrZero", "UIntPtr"),
                ("StringEmpty", "string"),
                ("IsLittleEndian", "System.BitConverter"),
            })
            {
                ReadyToRunMethod read = Assert.Single(methods,
                    method => method.SignatureString.Contains($".Read{suffix}(", StringComparison.Ordinal));
                foreach (FixupCell fixup in read.Fixups ?? Array.Empty<FixupCell>())
                {
                    Assert.Equal(ReadyToRunFixupKind.StringHandle, fixup.Signature.FixupKind);
                }

                ReadyToRunMethod address = Assert.Single(methods,
                    method => method.SignatureString.Contains($".Address{suffix}(", StringComparison.Ordinal));
                if (TestPaths.IsWasmTarget)
                {
                    IEnumerable<ReadyToRunSignature?> signatures =
                        (address.Fixups ?? Array.Empty<FixupCell>()).Select(fixup => fixup.Signature)
                        .Concat(reader.ImportSections
                            .Where(section => (section.Flags & ReadyToRunImportSectionFlags.Eager) != 0)
                            .SelectMany(section => section.Entries)
                            .Select(entry => entry.Signature));
                    Assert.Contains(signatures, signature =>
                        signature?.FixupKind == ReadyToRunFixupKind.TypeHandle &&
                        signature.ToString(formatting) == $"{declaringType} (TYPE_HANDLE)");
                }
            }
        }
    }

    [Theory]
    [InlineData(32, new byte[] { 0x57 }, 7)]
    [InlineData(33, new byte[] { 0x57 }, 5)]
    [InlineData(33, new byte[] { 0x5f }, 6)]
    [InlineData(33, new byte[] { 0xe7, 0x08 }, 7)]
    public void GCRefMapTokensFollowFormatVersion(ushort majorVersion, byte[] blob, int expectedToken)
    {
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(GCRefMapTokensFollowFormatVersion),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(GCRefMapTokensFollowFormatVersion),
            [
                new(nameof(GCRefMapTokensFollowFormatVersion), [new CrossgenAssembly(input)])
                {
                    OutputFileExtension = TestPaths.IsWasmTarget ? ".wasm" : ".dll",
                    Validate = Validate,
                },
            ]));

        void Validate(ReadyToRunReader reader)
        {
            ReadyToRunImportSection.ImportSectionEntry entry = reader.ImportSections
                .SelectMany(section => section.Entries).First(entry => entry.GCRefMapSize > 0);
            int offset = reader.GetOffset((int)entry.SignatureRVA);
            ushort originalVersion = reader.ReadyToRunHeader.MajorVersion;
            byte[] originalBytes = reader.Image.AsSpan(offset, blob.Length).ToArray();
            try
            {
                reader.ReadyToRunHeader.MajorVersion = majorVersion;
                blob.CopyTo(reader.Image, offset);
                GCRefMapDecoder decoder = new(reader, offset);
                Assert.Equal((CORCOMPILE_GCREFMAP_TOKENS)expectedToken, decoder.ReadToken());
                Assert.Equal(1, decoder.CurrentPos());
                Assert.Equal(CORCOMPILE_GCREFMAP_TOKENS.GCREFMAP_REF, decoder.ReadToken());
                Assert.Equal(2, decoder.CurrentPos());
                Assert.True(decoder.AtEnd());
            }
            finally
            {
                reader.ReadyToRunHeader.MajorVersion = originalVersion;
                originalBytes.CopyTo(reader.Image, offset);
            }
        }
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsXArchTarget))]
    [InlineData(false)]
    [InlineData(true)]
    public void ContextualReceiverMapsPreserveCallsiteKind(bool interior)
    {
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(ContextualReceiverMapsPreserveCallsiteKind),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(ContextualReceiverMapsPreserveCallsiteKind),
            [
                new(nameof(ContextualReceiverMapsPreserveCallsiteKind), [new CrossgenAssembly(input)])
                {
                    Validate = Validate,
                },
            ]));

        void Validate(ReadyToRunReader reader)
        {
            string typeName = interior ? "ReceiverMapValue.RoundTrip" : "IReceiverMap.RoundTrip";
            ReadyToRunImportSection.ImportSectionEntry entry = Assert.Single(
                reader.ImportSections.SelectMany(section => section.Entries),
                entry => entry.Signature?.ToString(new SignatureFormattingOptions())
                    .Contains(typeName, StringComparison.Ordinal) == true);
            Assert.NotNull(entry.GCRefMap);
            GCRefMapEntry receiver = Assert.Single(entry.GCRefMap.Entries,
                entry => entry.Token is CORCOMPILE_GCREFMAP_TOKENS.GCREFMAP_THIS_REF or
                    CORCOMPILE_GCREFMAP_TOKENS.GCREFMAP_THIS_BYREF);
            Assert.Equal(interior ? CORCOMPILE_GCREFMAP_TOKENS.GCREFMAP_THIS_BYREF :
                CORCOMPILE_GCREFMAP_TOKENS.GCREFMAP_THIS_REF, receiver.Token);
            Assert.Equal(8, entry.GCRefMap.Entries.Count(entry => entry.Token == CORCOMPILE_GCREFMAP_TOKENS.GCREFMAP_REF));
            Assert.Single(entry.GCRefMap.Entries, entry => entry.Token == CORCOMPILE_GCREFMAP_TOKENS.GCREFMAP_INTERIOR);
        }
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsXArchTarget))]
    [InlineData(1)]
    [InlineData(2)]
    public void ManagedHelperEagerRegistration(int parallelism)
    {
        var input = new CompiledAssembly
        {
            AssemblyName = nameof(ManagedHelperEagerRegistration),
            SourceResourceNames = ["ManagedHelpers/HelperCalls.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(ManagedHelperEagerRegistration),
            [
                new(nameof(ManagedHelperEagerRegistration), [new CrossgenAssembly(input)])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    AdditionalArgs =
                    [
                        "--unrooted-input-file-paths", TestPaths.SystemPrivateCoreLibPath,
                        "--parallelism", parallelism.ToString(),
                    ],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            Assert.True(R2RAssert.HasCompiledMethod(reader, "System.Threading.Thread", "PollGC", out string diagnostic), diagnostic);
            var formattingOptions = new SignatureFormattingOptions();
            var eagerHelperSignatures = new List<string>();
            foreach (ReadyToRunImportSection section in reader.ImportSections)
            {
                if ((section.Flags & ReadyToRunImportSectionFlags.Eager) == 0)
                    continue;

                foreach (ReadyToRunImportSection.ImportSectionEntry entry in section.Entries)
                {
                    if (entry.Signature?.FixupKind == ReadyToRunFixupKind.MethodEntry_ReadyToRun)
                    {
                        eagerHelperSignatures.Add(entry.Signature.ToString(formattingOptions));
                    }
                }
            }

            Assert.Contains(eagerHelperSignatures, signature =>
                signature.Contains("System.Threading.Thread.PollGC()", StringComparison.Ordinal));
        }
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    [InlineData(false)]
    [InlineData(true)]
    public void BasicCrossModuleInlining(bool stripInliningInfo)
    {
        var inlineableLib = new CompiledAssembly
        {
            AssemblyName = "InlineableLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/InlineableLib.cs"],
        };
        var basicCrossModuleInlining = new CompiledAssembly
        {
            AssemblyName = "BasicCrossModuleInlining",
            SourceResourceNames = ["CrossModuleInlining/BasicInlining.cs"],
            References = [inlineableLib]
        };

        var cgInlineableLib = new CrossgenAssembly(inlineableLib) { Kind = Crossgen2InputKind.Reference, Options = [Crossgen2AssemblyOption.CrossModuleOptimization] };
        var cgBasicCrossModuleInlining = new CrossgenAssembly(basicCrossModuleInlining);

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(BasicCrossModuleInlining),
            [new CrossgenCompilation(basicCrossModuleInlining.AssemblyName, [cgInlineableLib, cgBasicCrossModuleInlining])
            {
                AdditionalArgs = stripInliningInfo ? ["--strip-inlining-info"] : [],
                Validate = Validate,
            }])
        );

        void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasManifestRef(reader, "InlineableLib", out diag), diag);
            Assert.True(R2RAssert.HasFixupKindOnMethod(reader, ReadyToRunFixupKind.Check_IL_Body, "TestGetValue", out diag), diag);
            Assert.True(R2RAssert.HasFixupKindOnMethod(reader, ReadyToRunFixupKind.Check_IL_Body, "TestGetString", out diag), diag);
            Assert.Equal(!stripInliningInfo, reader.ReadyToRunHeader.Sections.ContainsKey(ReadyToRunSectionType.CrossModuleInlineInfo));
            if (!stripInliningInfo)
            {
                Assert.True(R2RAssert.HasCrossModuleInlinedMethod(reader, "TestGetValue", "GetValue", out diag), diag);
                Assert.True(R2RAssert.HasCrossModuleInlinedMethod(reader, "TestGetString", "GetString", out diag), diag);
                Assert.True(R2RAssert.HasCrossModuleInliningInfo(reader, out diag), diag);
            }
        }
    }

    [Fact]
    public void GenericParameterNamesDoNotCollide()
    {
        var assembly = new CompiledAssembly
        {
            AssemblyName = nameof(GenericParameterNamesDoNotCollide),
            SourceResourceNames = ["VirtualMethodGenerics/GenericParameterNames.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(GenericParameterNamesDoNotCollide),
            [
                new(nameof(GenericParameterNamesDoNotCollide), [new CrossgenAssembly(assembly)])
            ]));
    }

    [Fact]
    public void GenericTypeConstraintsAllowVariantParameters()
    {
        var genericTypeConstraints = new CompiledAssembly
        {
            AssemblyName = nameof(GenericTypeConstraintsAllowVariantParameters),
            SourceResourceNames = ["TypeValidation/GenericTypeConstraints.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(GenericTypeConstraintsAllowVariantParameters),
            [
                new(nameof(GenericTypeConstraintsAllowVariantParameters), [new CrossgenAssembly(genericTypeConstraints)])
                {
                    AdditionalArgs =
                    {
                        "--compile-no-methods",
                        "--type-validation",
                        "AutomaticWithLogging",
                    },
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            Assert.True(
                (reader.ReadyToRunHeader.Flags & (uint)ReadyToRunFlags.READYTORUN_FLAG_SkipTypeValidation) != 0,
                "Expected the ReadyToRun image to skip runtime type validation.");
        }
    }

    [Fact]
    public void StructConstrainedPrimitiveInstantiations()
    {
        var structConstrainedGenerics = new CompiledAssembly
        {
            AssemblyName = nameof(StructConstrainedPrimitiveInstantiations),
            SourceResourceNames = ["PrimitiveInstantiations/StructConstrainedGenerics.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(StructConstrainedPrimitiveInstantiations),
            [
                new(nameof(StructConstrainedPrimitiveInstantiations), [new CrossgenAssembly(structConstrainedGenerics)])
                {
                    Options = [Crossgen2Option.Optimize],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;

            Assert.True(R2RAssert.HasCompiledMethod(reader, "StructConstrainedGenerics", "StructConstrained", out diag, ["int"]), diag);
            Assert.True(R2RAssert.HasCompiledMethod(reader, "StructConstrainedGenerics", "UnmanagedConstrained", out diag, ["int"]), diag);
            Assert.True(R2RAssert.HasCompiledMethod(reader, "StructConstrainedBox`1<int>", "GetValueHashCode", out diag), diag);
            Assert.True(R2RAssert.HasInlinedMethod(reader, "CallInlineableStructConstrained", "InlineableStructConstrained", out diag), diag);
            Assert.True(R2RAssert.HasInlinedMethod(reader, "CallInlineableUnmanagedConstrained", "InlineableUnmanagedConstrained", out diag), diag);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastFoldingRespectsVersionBubble(bool inputBubble)
    {
        var castFolding = new CompiledAssembly
        {
            AssemblyName = nameof(CastFoldingRespectsVersionBubble),
            SourceResourceNames = ["CastFolding/CastFolding.cs"],
        };

        // With --input-bubble and no explicit bubble references, the framework is in the version bubble.
        List<Crossgen2Option> options = inputBubble ? [Crossgen2Option.InputBubble, Crossgen2Option.Optimize] : [Crossgen2Option.Optimize];

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(CastFoldingRespectsVersionBubble),
            [
                new(nameof(CastFoldingRespectsVersionBubble), [new CrossgenAssembly(castFolding)])
                {
                    Options = options,
                    Validate = Validate,
                },
            ]));

        void Validate(ReadyToRunReader reader)
        {
            // Box and isinst reference their types through NEW_OBJECT/IS_INSTANCE_OF imports
            // or TYPE_HANDLE fixups depending on the target, so look for the type in any import.
            var formattingOptions = new SignatureFormattingOptions();
            var importedTypes = new HashSet<string>();
            foreach (ReadyToRunImportSection section in reader.ImportSections)
            {
                foreach (ReadyToRunImportSection.ImportSectionEntry entry in section.Entries)
                {
                    string? signature = entry.Signature?.ToString(formattingOptions);
                    int kindStart = signature?.LastIndexOf(" (", StringComparison.Ordinal) ?? -1;
                    if (kindStart > 0)
                        importedTypes.Add(signature![..kindStart]);
                }
            }

            string diagnostic = $"Imported types: [{string.Join(", ", importedTypes)}]";

            // Value type casts to other non-interface types fold, along with their boxes.
            Assert.False(importedTypes.Contains("char"), diagnostic);
            Assert.False(importedTypes.Contains("byte"), diagnostic);
            Assert.False(importedTypes.Contains("SourceStruct"), diagnostic);
            Assert.False(importedTypes.Contains("TargetStruct"), diagnostic);
            Assert.False(importedTypes.Contains("System.Enum"), diagnostic);

            // Casts to interfaces fold only when every type in the hierarchy is in the version bubble,
            // which includes System.Object and System.ValueType only with the framework in the bubble.
            Assert.True(importedTypes.Contains("ControlStruct") != inputBubble, diagnostic);
            Assert.True(importedTypes.Contains("INotImplemented") != inputBubble, diagnostic);
            Assert.True(importedTypes.Contains("INotImplementedByClass") != inputBubble, diagnostic);

            // Interfaces have no base type, so typeof(...) assignability checks between them fold whenever
            // the target and every inherited interface are in the version bubble, including for shared
            // generics. Per assembly, IsAssignableFrom stays only for the IComparable target and
            // IsAssignableTo only for the interface that inherits IDisposable.
            Assert.True(importedTypes.Any(s => s.Contains("System.Type.IsAssignableFrom(", StringComparison.Ordinal)) != inputBubble, diagnostic);
            Assert.True(importedTypes.Any(s => s.Contains("System.Type.IsAssignableTo(", StringComparison.Ordinal)) != inputBubble, diagnostic);

            // Variant and COM casts are never folded.
            Assert.True(importedTypes.Contains("IVariant`1<SealedClass>"), diagnostic);
            Assert.True(importedTypes.Contains("INotImplementedByCom"), diagnostic);
        }
    }

    [Fact]
    public void EmbedClassHandleAndInterfaceDevirtRespectVersionBubble()
    {
        var externalLib = new CompiledAssembly
        {
            AssemblyName = "ExternalLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/ExternalLib.cs"],
        };
        var testAssembly = new CompiledAssembly
        {
            AssemblyName = nameof(EmbedClassHandleAndInterfaceDevirtRespectVersionBubble),
            SourceResourceNames = ["CrossModuleInlining/DevirtExternalTypeArg.cs"],
            References = [externalLib],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(EmbedClassHandleAndInterfaceDevirtRespectVersionBubble),
            [
                new(nameof(EmbedClassHandleAndInterfaceDevirtRespectVersionBubble),
                    [
                        new CrossgenAssembly(externalLib)
                        {
                            Kind = Crossgen2InputKind.Reference,
                        },
                        new CrossgenAssembly(testAssembly),
                    ])
                {
                    Options = [Crossgen2Option.Optimize],
                    Validate = Validate,
                },
            ]));

        void Validate(ReadyToRunReader reader)
        {
            List<ReadyToRunMethod> methods = R2RAssert.GetAllMethods(reader);

            // Methods embedding class handles to external type instantiations (via typeof or guarded class devirtualization)
            // should compile cleanly into the R2R image without throwing RequiresRuntimeJitException.
            Assert.True(methods.Any(m => m.Name == "GetExternalConstructedType"));
            Assert.True(methods.Any(m => m.Name == "CallVirtualOnExternalArg"));
            Assert.True(methods.Any(m => m.Name == "CallGuardedInterfaceOnLocalArg"));
            Assert.True(methods.Any(m => m.Name == "CallInterfaceOnLocalArg"));
            Assert.True(methods.Any(m => m.Name == "CallGuardedInterfaceOnExternalArg"));
            Assert.True(methods.Any(m => m.Name == "CallInterfaceOnExternalArg"));
            // CallDevirtOnCrossModuleCreatedType attempts to embed a class handle for an array of an external
            // type not referenced in the input module's TypeRef table (propagated via [NonVersionable] inlining),
            // which cannot be encoded in the R2R signature and must fall back to runtime JIT.
            Assert.False(methods.Any(m => m.Name == "CallDevirtOnCrossModuleCreatedType"));

            var importedTypes = new HashSet<string>();
            var allImports = new HashSet<string>();
            var formattingOptions = new SignatureFormattingOptions();
            foreach (ReadyToRunImportSection section in reader.ImportSections)
            {
                foreach (ReadyToRunImportSection.ImportSectionEntry entry in section.Entries)
                {
                    if (entry.Signature is null)
                        continue;

                    string signature = entry.Signature.ToString(formattingOptions);
                    allImports.Add(signature);
                    int kindStart = signature.LastIndexOf(" (", StringComparison.Ordinal);
                    if (kindStart <= 0)
                        continue;

                    importedTypes.Add(signature[..kindStart]);
                }
            }

            string d = $"All imports: [{string.Join(", ", allImports)}]";
            Assert.True(importedTypes.Contains("GenericImpl`1<ExternalLib+ExternalType>"), d);
            // Calling a virtual class method on GenericImpl<ExternalType> emits a class VIRTUAL_ENTRY import.
            Assert.True(importedTypes.Contains("int GenericImpl`1<ExternalLib+ExternalType>.GetId()"), d);
            // Interface devirtualization succeeds for GenericImpl<LocalTag> (resolving ITestInterface.GetId()
            // to GenericImpl<LocalTag>.GetId()) and is blocked for GenericImpl<ExternalType> (retaining
            // the ITestInterface.GetId() VIRTUAL_ENTRY import).
            Assert.True(allImports.Any(s => s.Contains("GenericImpl`1<LocalTag>.GetId()", StringComparison.Ordinal)), d);
            Assert.True(importedTypes.Contains("int ITestInterface.GetId()"), d);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ComparerAndPerInstantiationIntrinsicsRespectVersionBubble(bool inputBubble)
    {
        var externalLib = new CompiledAssembly
        {
            AssemblyName = "ExternalLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/ExternalLib.cs"],
        };
        var testAssembly = new CompiledAssembly
        {
            AssemblyName = nameof(ComparerAndPerInstantiationIntrinsicsRespectVersionBubble),
            SourceResourceNames = ["CastFolding/ComparerFolding.cs"],
            References = [externalLib],
        };

        List<Crossgen2Option> options = inputBubble
            ? [Crossgen2Option.Composite, Crossgen2Option.Optimize]
            : [Crossgen2Option.Optimize];

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(ComparerAndPerInstantiationIntrinsicsRespectVersionBubble),
            [
                new(nameof(ComparerAndPerInstantiationIntrinsicsRespectVersionBubble),
                    [
                        new CrossgenAssembly(externalLib) { Kind = Crossgen2InputKind.Reference },
                        new CrossgenAssembly(testAssembly),
                    ])
                {
                    Options = options,
                    AdditionalArgs = inputBubble
                        ? ["--unrooted-input-file-paths", TestPaths.SystemPrivateCoreLibPath]
                        : ["--opt-cross-module", "System.Private.CoreLib"],
                    Validate = Validate,
                },
            ]));

        void Validate(ReadyToRunReader reader)
        {
            var formattingOptions = new SignatureFormattingOptions();
            List<ReadyToRunMethod> methods = R2RAssert.GetAllMethods(reader);

            bool HasFixupContaining(string methodName, string substring, out string diag)
            {
                ReadyToRunMethod method = Assert.Single(methods,
                    m => m.Name == methodName);
                var fixups = (method.Fixups ?? Array.Empty<FixupCell>()).Select(f => f.Signature.ToString(formattingOptions)).ToList();
                diag = $"{methodName}: [{string.Join(", ", fixups)}]";
                return fixups.Any(s => s.Contains(substring, StringComparison.Ordinal));
            }

            var importedTypes = new HashSet<string>();
            foreach (ReadyToRunImportSection section in reader.ImportSections)
            {
                foreach (ReadyToRunImportSection.ImportSectionEntry entry in section.Entries)
                {
                    if (entry.Signature is null)
                        continue;

                    string signature = entry.Signature.ToString(formattingOptions);
                    int kindStart = signature.LastIndexOf(" (", StringComparison.Ordinal);
                    if (kindStart <= 0)
                        continue;

                    importedTypes.Add(signature[..kindStart]);
                }
            }

            string d = $"Imported types: [{string.Join(", ", importedTypes)}]";
            // EqualityComparer<T>.Default exact return type inference folds `is ICheckComparer<T>`
            // (eliminating the ICheckComparer<T> cast import when ObjectEqualityComparer<T> is in the bubble)
            // only when T and its non-Object/ValueType base hierarchy version with the current bubble.
            Assert.True(importedTypes.Contains("ICheckComparer`1<LocalStruct>") != inputBubble, d);
            Assert.True(importedTypes.Contains("ICheckComparer`1<LocalSealedClass>") != inputBubble, d);
            Assert.True(importedTypes.Contains("ICheckComparer`1<LocalDerivedFromExternal>"), d);
            Assert.True(importedTypes.Contains("ICheckComparer`1<ExternalLib+ExternalStruct>"), d);
            Assert.True(importedTypes.Contains("ICheckComparer`1<ExternalLib+ExternalType>"), d);

            // Per-instantiation synthesized intrinsics (EqualityComparer<T>.Create / RuntimeHelpers.IsBitwiseEquatable<T>)
            // inline only when T versions with the bubble or opt-cross-module set.
            if (inputBubble)
                Assert.Contains(importedTypes, s => s.Contains("ObjectEqualityComparer`1<LocalStruct>", StringComparison.Ordinal));
            Assert.DoesNotContain(importedTypes, s => s.Contains("ObjectEqualityComparer`1<ExternalLib+ExternalStruct>", StringComparison.Ordinal));
            Assert.False(HasFixupContaining("ExternalStructDefaultComparerEquals", "System.ValueType.Equals", out d), d);
            Assert.False(HasFixupContaining("SharedGenericSpanIndexOf", "UnreachableException", out d), d);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void DebugInfoEmissionFollowsStripOption(bool optimize, bool stripDebugInfo)
    {
        List<string> args = [];
        if (!optimize)
        {
            args.Add("--optimize-disabled");
        }
        if (stripDebugInfo)
        {
            args.Add("--strip-debug-info");
        }

        CompiledAssembly input = new()
        {
            AssemblyName = nameof(DebugInfoEmissionFollowsStripOption),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(DebugInfoEmissionFollowsStripOption),
            [
                new(nameof(DebugInfoEmissionFollowsStripOption), [new CrossgenAssembly(input)])
                {
                    Options = optimize ? [Crossgen2Option.Optimize] : [],
                    AdditionalArgs = args,
                    OutputFileExtension = TestPaths.IsWasmTarget ? ".wasm" : ".dll",
                    Validate = reader =>
                    {
                        Assert.Equal(!stripDebugInfo, reader.ReadyToRunHeader.Sections.ContainsKey(ReadyToRunSectionType.DebugInfo));
                        List<ReadyToRunMethod> methods = R2RAssert.GetAllMethods(reader);
                        Assert.NotEmpty(methods);
                        if (stripDebugInfo)
                        {
                            Assert.All(methods, method =>
                                Assert.All(method.RuntimeFunctions, runtimeFunction => Assert.Null(runtimeFunction.DebugInfo)));
                        }
                        else
                        {
                            Assert.Contains(methods, method => method.RuntimeFunctions.Any(runtimeFunction =>
                                runtimeFunction.DebugInfo is DebugInfo debugInfo &&
                                debugInfo.BoundsList.Count > 0 && debugInfo.VariablesList.Count > 0));
                        }
                    },
                },
            ]));
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsNotReleaseCoreCLR))]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void DebugInfoGenerationFollowsStripOption(bool optimize, bool stripDebugInfo)
    {
        string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            string input = Path.Combine(directory, "DebugInfo.dll");
            R2RTestCaseCompiler compiler = new([TestPaths.SystemPrivateCoreLibPath]);
            compiler.CompileAssembly("DebugInfo",
                ["public static class DebugInfo { public static int Add(int x, int y) => x + y; }"], input);
            List<string> args =
            [
                input, "-r", Path.Combine(TestPaths.LibrariesDir, "*.dll"),
                "--targetos", TestPaths.TargetOS, "--targetarch", TestPaths.TargetArchitecture,
                "--out", Path.Combine(directory, TestPaths.IsWasmTarget ? "DebugInfo.wasm" : "DebugInfo.r2r.dll"),
                "--codegenopt", "JitDump=DebugInfo:Add",
                optimize ? "--optimize" : "--optimize-disabled",
            ];
            if (stripDebugInfo)
            {
                args.Add("--strip-debug-info");
            }

            R2RCompilationResult result = new R2RDriver(_output).Compile(args);
            Assert.True(result.Success, result.StandardError + result.StandardOutput);
            Assert.Contains($"OPTIONS: compDbgInfo = {(stripDebugInfo ? "false" : "true")}", result.StandardOutput);
            Assert.Contains($"OPTIONS: compDbgCode = {(optimize ? "false" : "true")}", result.StandardOutput);
            Assert.Equal(!stripDebugInfo, result.StandardOutput.Contains("In genIPmappingGen()", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    [InlineData(false)]
    [InlineData(true)]
    public void WasmRuntimeFunctionPaddingPreservesTableSlots(bool composite)
    {
        string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            StringBuilder source = new("public static class PaddingMethods { public static int Step(int value) => (value * 3) ^ (value >> 1);");
            for (int method = 0; method < 4; method++)
            {
                source.Append($"public static int M{method}(int value) {{");
                // Disjoint EH regions force a virtual-IP span that requires interior padding.
                for (int statement = 0; statement < 64; statement++)
                {
                    source.Append("try { value = Step(value); } finally { value = Step(value); }");
                }
                source.Append("return value; }");
            }
            source.Append('}');

            string input = Path.Combine(directory, "PaddingMethods.dll");
            string output = Path.Combine(directory, "composite-r2r.wasm");
            R2RTestCaseCompiler compiler = new([TestPaths.SystemPrivateCoreLibPath]);
            compiler.CompileAssembly("PaddingMethods", [source.ToString()], input);
            List<string> args =
            [
                input, "-r", Path.Combine(TestPaths.LibrariesDir, "*.dll"),
                "--targetos", TestPaths.TargetOS, "--targetarch", TestPaths.TargetArchitecture,
                "--out", output, "--optimize-disabled",
            ];
            if (composite)
            {
                args.Add("--composite");
            }

            R2RCompilationResult result = new R2RDriver(_output).Compile(args);
            Assert.True(result.Success, result.StandardError + result.StandardOutput);
            ReadyToRunReader reader = new(new SimpleAssemblyResolver([TestPaths.SystemPrivateCoreLibPath, input]), output);
            List<ReadyToRunMethod> methods = R2RAssert.GetAllMethods(reader)
                .Where(method => method.Name.StartsWith("M", StringComparison.Ordinal))
                .ToList();
            Assert.Equal(4, methods.Count);
            int[] ordinals = methods.SelectMany(method => method.RuntimeFunctions)
                .Select(function => function.Id)
                .Order()
                .ToArray();
            Assert.Contains(Enumerable.Range(1, ordinals.Length - 1), index => ordinals[index] > ordinals[index - 1] + 1);
            WasmR2RAssert.AssertRuntimeFunctionGroups(reader);
            WasmR2RAssert.AssertRuntimeFunctionDump(reader);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void WasmSectionContentsDump(bool composite, bool noMethods)
    {
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(WasmSectionContentsDump),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(WasmSectionContentsDump),
            [
                new(nameof(WasmSectionContentsDump), [new CrossgenAssembly(input)])
                {
                    Options = composite ? [Crossgen2Option.Composite] : [],
                    AdditionalArgs = noMethods ? ["--compile-no-methods"] : [],
                    OutputFileExtension = ".wasm",
                    Validate = noMethods ? WasmR2RAssert.AssertEmptyRuntimeFunctionDump : WasmR2RAssert.AssertGCInfoDump,
                },
            ]));
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    [InlineData(false)]
    [InlineData(true)]
    public void WasmStructGCFieldsArePinned(bool optimize)
    {
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(WasmStructGCFieldsArePinned),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(WasmStructGCFieldsArePinned),
            [
                new(nameof(WasmStructGCFieldsArePinned), [new CrossgenAssembly(input)])
                {
                    Options = optimize ? [Crossgen2Option.Optimize] : [],
                    AdditionalArgs = optimize ? [] : ["--optimize-disabled"],
                    OutputFileExtension = ".wasm",
                    Validate = reader =>
                    {
                        ReadyToRunMethod method = Assert.Single(R2RAssert.GetAllMethods(reader),
                            method => method.SignatureString.Contains(".StructGCFields(", StringComparison.Ordinal));
                        ILCompiler.Reflection.ReadyToRun.Cdac.CdacGcInfo gcInfo =
                            Assert.IsType<ILCompiler.Reflection.ReadyToRun.Cdac.CdacGcInfo>(method.GcInfo);
                        Assert.True(gcInfo.NumUntrackedSlots >= 2);
                        Assert.Contains(gcInfo.Slots,
                            slot => (slot.Flags & GcSlotFlags.GC_SLOT_INTERIOR) != 0);
                        Assert.Contains(gcInfo.Slots,
                            slot => (slot.Flags & GcSlotFlags.GC_SLOT_INTERIOR) == 0);
                        Assert.All(gcInfo.Slots, slot =>
                            Assert.Equal(GcSlotFlags.GC_SLOT_PINNED, slot.Flags & GcSlotFlags.GC_SLOT_PINNED));
                    },
                },
            ]));
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    [InlineData("StoreReference", 1)]
    [InlineData("CopyReferences", 2)]
    public void WasmHelperCellLoadsFoldOffsets(string methodName, int expectedLoads)
    {
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(WasmHelperCellLoadsFoldOffsets),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(WasmHelperCellLoadsFoldOffsets),
            [
                new(nameof(WasmHelperCellLoadsFoldOffsets), [new CrossgenAssembly(input)])
                {
                    OutputFileExtension = ".wasm",
                    Options = [Crossgen2Option.Optimize],
                    Validate = reader =>
                    {
                        ReadyToRunMethod method = Assert.Single(R2RAssert.GetAllMethods(reader),
                            method => method.SignatureString.Contains(methodName, StringComparison.Ordinal));
                        RuntimeFunction root = Assert.Single(method.RuntimeFunctions);
                        WebcilImageReader webcilReader = Assert.IsType<WebcilImageReader>(reader.CompositeReader);
                        uint tableIndex = checked(reader.WasmMinFunctionTableIndex + (uint)root.Id);
                        int functionIndex = webcilReader.GetFunctionIndexFromTableIndex(tableIndex);
                        WebcilImageReader.WasmFunctionInfo body =
                            Assert.IsType<WebcilImageReader.WasmFunctionInfo>(webcilReader.GetWasmFunctionBody(functionIndex));
                        ReadOnlySpan<byte> code = body.Image.AsSpan(body.InstructionOffset, body.InstructionLength);

                        // global.get imageBase; i32.load align=1, followed by its relocated offset.
                        ReadOnlySpan<byte> prefix = [0x23, 0x01, 0x28, 0x00];
                        int loads = 0;
                        while (code.IndexOf(prefix) is int position && position >= 0)
                        {
                            code = code[(position + prefix.Length)..];
                            int offset = 0;
                            while ((code[offset++] & 0x80) != 0)
                            {
                            }
                            // Loading the entrypoint immediately follows the helper-cell load.
                            if (code[offset..] is [0x28, 0x00, 0x00, 0x11, ..])
                            {
                                Assert.NotEqual((byte)0, code[0]);
                                loads++;
                            }
                        }
                        Assert.Equal(expectedLoads, loads);
                    },
                },
            ]));
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    public void WasmWebcilModule()
    {
        var wasmWebcilModule = new CompiledAssembly
        {
            AssemblyName = nameof(WasmWebcilModule),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(WasmWebcilModule),
            [
                new(nameof(WasmWebcilModule), [new CrossgenAssembly(wasmWebcilModule)])
                {
                    OutputFileExtension = ".wasm",
                    Validate = ValidateDefault,
                },
                new("WasmWebcilModuleNoDebugInfo", [new CrossgenAssembly(wasmWebcilModule)])
                {
                    OutputFileExtension = ".wasm",
                    AdditionalArgs = ["--wasm-debug-info=none"],
                    Validate = ValidateNone,
                },
                new("WasmWebcilModuleStrippedDebugInfo", [new CrossgenAssembly(wasmWebcilModule)])
                {
                    OutputFileExtension = ".wasm",
                    AdditionalArgs = ["--strip-debug-info"],
                    Validate = ValidateStripped,
                },
                new("WasmWebcilModuleCompositeCalls", [new CrossgenAssembly(wasmWebcilModule)])
                {
                    OutputFileExtension = ".wasm",
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    AdditionalArgs =
                    [
                        "--unrooted-input-file-paths", TestPaths.SystemPrivateCoreLibPath,
                    ],
                    Validate = ValidateDefault,
                },
                new("WasmWebcilModuleCompositeCallsStrippedDebugInfo", [new CrossgenAssembly(wasmWebcilModule)])
                {
                    OutputFileExtension = ".wasm",
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    AdditionalArgs =
                    [
                        "--unrooted-input-file-paths", TestPaths.SystemPrivateCoreLibPath,
                        "--strip-debug-info",
                    ],
                    Validate = ValidateStripped,
                },
                new("WasmWebcilModuleSymbolMap", [new CrossgenAssembly(wasmWebcilModule)])
                {
                    OutputFileExtension = ".wasm",
                    AdditionalArgs = ["--wasm-debug-info=symbol-map"],
                    Validate = ValidateSymbolMap,
                },
                new("WasmWebcilModuleAllDebugInfo", [new CrossgenAssembly(wasmWebcilModule)])
                {
                    OutputFileExtension = ".wasm",
                    AdditionalArgs = ["--wasm-debug-info=name,symbol-map"],
                    Validate = ValidateAll,
                },
            ]));

        static void ValidateStripped(ReadyToRunReader reader)
        {
            Assert.False(reader.ReadyToRunHeader.Sections.ContainsKey(ReadyToRunSectionType.DebugInfo));
            Assert.All(R2RAssert.GetAllMethods(reader), method =>
                Assert.All(method.RuntimeFunctions, runtimeFunction => Assert.Null(runtimeFunction.DebugInfo)));
            WasmR2RAssert.AssertFrameIdentityPrologs(Assert.IsType<WebcilImageReader>(reader.CompositeReader));
        }

        static void ValidateDefault(ReadyToRunReader reader)
        {
            const byte WasmI32 = 0x7F;
            const byte WasmF64 = 0x7C;
            const byte WasmV128 = 0x7B;
            const int WasmEncodedFrameBase = 2;
            const int WasmLocalRegisterBase = 3;

            WasmR2RAssert.AssertRuntimeFunctionGroups(reader);
            var webcilReader = Assert.IsType<WebcilImageReader>(reader.CompositeReader);
            WasmR2RAssert.AssertFrameIdentityPrologs(webcilReader);
            Assert.True(webcilReader.IsWasmWrapped);
            Assert.Equal(WasmMachine.Wasm32, reader.Machine);
            Assert.False(File.Exists(Path.ChangeExtension(reader.Filename, ".symbols")));

            List<ReadyToRunMethod> methods = R2RAssert.GetAllMethods(reader);
            Assert.True(methods.Exists(method =>
                method.SignatureString.Contains("AddIntegers", StringComparison.Ordinal)));

            // The variable debug-info checks validate the encoding contract rather than exact
            // codegen: register records must name a declared wasm local of the expected type, and
            // stack records must be frame-relative slots. Native offsets, frame layout, and
            // instruction selection are deliberately not pinned.
            foreach (ReadyToRunMethod method in methods)
            {
                foreach (RuntimeFunction runtimeFunction in method.RuntimeFunctions)
                {
                    if (runtimeFunction.DebugInfo is DebugInfo debugInfo)
                    {
                        AssertValidRecords(debugInfo.VariablesList, ResolveWasmBody(reader, webcilReader, runtimeFunction));
                    }
                }
            }

            // Optimized code keeps tracked variables, including vectors, in wasm locals.
            ReadyToRunMethod optimizedTrackedVariables = GetMethod(methods, "OptimizedTrackedVariables");
            RuntimeFunction optimizedRoot = GetRoot(optimizedTrackedVariables);
            WebcilImageReader.WasmFunctionInfo optimizedBody = ResolveWasmBody(reader, webcilReader, optimizedRoot);
            AssertRegisterRecord(optimizedRoot, optimizedBody, VariableType.Parameter, 0, WasmI32);
            AssertRegisterRecord(optimizedRoot, optimizedBody, VariableType.Parameter, 1, WasmI32);
            AssertRegisterRecord(optimizedRoot, optimizedBody, VariableType.Local, 0, WasmI32);
            ReadyToRunMethod optimizedVectorVariables = GetMethod(methods, "OptimizedVectorVariables");
            RuntimeFunction optimizedVectorRoot = GetRoot(optimizedVectorVariables);
            WebcilImageReader.WasmFunctionInfo optimizedVectorBody =
                ResolveWasmBody(reader, webcilReader, optimizedVectorRoot);
            AssertRegisterRecord(optimizedVectorRoot, optimizedVectorBody, VariableType.Parameter, 0, WasmV128);
            AssertRegisterRecord(optimizedVectorRoot, optimizedVectorBody, VariableType.Parameter, 1, WasmV128);
            AssertRegisterRecord(optimizedVectorRoot, optimizedVectorBody, VariableType.Local, 0, WasmV128);

            // Unoptimized code receives parameters in wasm locals and then homes them to the frame.
            ReadyToRunMethod leafFrameLocal = GetMethod(methods, "LeafFrameLocal");
            Assert.Equal(new[] { "int" }, leafFrameLocal.LocalSignature);
            RuntimeFunction leafRoot = GetRoot(leafFrameLocal);
            WebcilImageReader.WasmFunctionInfo leafBody = ResolveWasmBody(reader, webcilReader, leafRoot);
            AssertHomedParameter(leafRoot, leafBody, 0, WasmI32, VarLocType.VLT_STK);
            NativeVarInfo leafLocal = AssertStackRecord(leafRoot, VariableType.Local, 0, VarLocType.VLT_STK);
            AssertReferencesFrameOffset(leafBody, leafLocal.VariableLocation.Data2);

            // localloc gives the root a frame pointer distinct from SP; stack records remain
            // relative to the logical frame.
            ReadyToRunMethod locallocFrameLocal = GetMethod(methods, "LocallocFrameLocal");
            Assert.Equal(new[] { "int" }, locallocFrameLocal.LocalSignature);
            RuntimeFunction locallocRoot = GetRoot(locallocFrameLocal);
            WebcilImageReader.WasmFunctionInfo locallocBody = ResolveWasmBody(reader, webcilReader, locallocRoot);
            NativeVarInfo locallocParameter = AssertHomedParameter(locallocRoot, locallocBody, 0, WasmI32, VarLocType.VLT_STK);
            AssertReferencesFrameOffset(locallocBody, locallocParameter.VariableLocation.Data2);
            AssertStackRecord(locallocRoot, VariableType.Local, 0, VarLocType.VLT_STK);

            // Floating-point values use the same local encoding, and a double homed to the frame
            // occupies two 32-bit slots.
            ReadyToRunMethod addDoubles = GetMethod(methods, "AddDoubles");
            RuntimeFunction addDoublesRoot = GetRoot(addDoubles);
            WebcilImageReader.WasmFunctionInfo addDoublesBody = ResolveWasmBody(reader, webcilReader, addDoublesRoot);
            AssertHomedParameter(addDoublesRoot, addDoublesBody, 0, WasmF64, VarLocType.VLT_STK2);
            AssertHomedParameter(addDoublesRoot, addDoublesBody, 1, WasmF64, VarLocType.VLT_STK2);

            // Reads static data, so the JIT materializes the image base via a well-known-global global.get.
            ReadyToRunMethod sumStaticData = GetMethod(methods, "SumStaticData");
            RuntimeFunction sumStaticRoot = GetRoot(sumStaticData);
            AssertRegisterRecord(
                sumStaticRoot,
                ResolveWasmBody(reader, webcilReader, sumStaticRoot),
                VariableType.Parameter,
                0,
                WasmI32);

            // Has a try/finally, so the JIT materializes the table base via a well-known-global global.get.
            // Variable records describe the root method's frame; funclets do not report scopes.
            ReadyToRunMethod sumWithFinally = GetMethod(methods, "SumWithFinally");
            RuntimeFunction sumWithFinallyRoot = GetRoot(sumWithFinally);
            AssertHomedParameter(
                sumWithFinallyRoot,
                ResolveWasmBody(reader, webcilReader, sumWithFinallyRoot),
                0,
                WasmI32,
                VarLocType.VLT_STK);
            AssertStackRecord(sumWithFinallyRoot, VariableType.Local, 0, VarLocType.VLT_STK);
            Assert.Single(sumWithFinally.RuntimeFunctions, runtimeFunction =>
                runtimeFunction.WasmIsFunclet && runtimeFunction.DebugInfo is null);

            // A GC reference kept live in the parent frame across a GC reached from a finally
            // funclet. The funclet addresses the same frame slot through the parent frame.
            ReadyToRunMethod gcLocalAcrossFinally = GetMethod(methods, "GcLocalAcrossFinally");
            Assert.Equal(
                new[] { "Webcil.WasmWebcilModule+GcMarker", "int" },
                gcLocalAcrossFinally.LocalSignature);
            RuntimeFunction gcLocalRoot = GetRoot(gcLocalAcrossFinally);
            AssertHomedParameter(
                gcLocalRoot,
                ResolveWasmBody(reader, webcilReader, gcLocalRoot),
                0,
                WasmI32,
                VarLocType.VLT_STK);
            NativeVarInfo gcMarker = AssertStackRecord(gcLocalRoot, VariableType.Local, 0, VarLocType.VLT_STK);
            AssertStackRecord(gcLocalRoot, VariableType.Local, 1, VarLocType.VLT_STK);
            AssertFrameGcSlot(gcLocalAcrossFinally, gcMarker);
            AssertSafepointCovered(gcLocalAcrossFinally, gcLocalRoot, gcMarker);
            RuntimeFunction gcLocalFunclet = Assert.Single(gcLocalAcrossFinally.RuntimeFunctions, runtimeFunction =>
                runtimeFunction.WasmIsFunclet && runtimeFunction.DebugInfo is null);
            AssertReferencesFrameOffset(
                ResolveWasmBody(reader, webcilReader, gcLocalFunclet),
                gcMarker.VariableLocation.Data2);

            ReadyToRunMethod locallocAcrossFinally = GetMethod(methods, "LocallocAcrossFinally");
            Assert.Equal(new[] { "int", "int*", "int" }, locallocAcrossFinally.LocalSignature);
            RuntimeFunction locallocFinallyRoot = GetRoot(locallocAcrossFinally);
            WebcilImageReader.WasmFunctionInfo locallocFinallyBody =
                ResolveWasmBody(reader, webcilReader, locallocFinallyRoot);
            NativeVarInfo locallocFinallyParameter =
                AssertHomedParameter(locallocFinallyRoot, locallocFinallyBody, 0, WasmI32, VarLocType.VLT_STK);
            AssertReferencesFrameOffset(locallocFinallyBody, locallocFinallyParameter.VariableLocation.Data2);
            for (int localIndex = 0; localIndex < 3; localIndex++)
            {
                AssertStackRecord(locallocFinallyRoot, VariableType.Local, localIndex, VarLocType.VLT_STK);
            }
            Assert.Single(locallocAcrossFinally.RuntimeFunctions, runtimeFunction =>
                runtimeFunction.WasmIsFunclet && runtimeFunction.DebugInfo is null);

            // Same-typed GC locals, including a null reference, keep distinct frame slots. Wasm opens
            // every method-wide scope in the first emitted block, so the locals share one range.
            ReadyToRunMethod gcSlotIdentity = GetMethod(methods, "GcSlotIdentity");
            Assert.Equal(
                new[]
                {
                    "Webcil.WasmWebcilModule+GcMarker",
                    "Webcil.WasmWebcilModule+GcMarker",
                    "Webcil.WasmWebcilModule+GcMarker",
                    "int",
                },
                gcSlotIdentity.LocalSignature);
            RuntimeFunction gcSlotRoot = GetRoot(gcSlotIdentity);
            NativeVarInfo[] slotLocals = new NativeVarInfo[4];
            for (int localIndex = 0; localIndex < slotLocals.Length; localIndex++)
            {
                slotLocals[localIndex] = AssertStackRecord(gcSlotRoot, VariableType.Local, localIndex, VarLocType.VLT_STK);
            }
            Assert.All(slotLocals, local =>
            {
                Assert.Equal(slotLocals[0].StartOffset, local.StartOffset);
                Assert.Equal(slotLocals[0].EndOffset, local.EndOffset);
            });
            Assert.Equal(slotLocals.Length, slotLocals.Select(local => local.VariableLocation.Data2).Distinct().Count());
            NativeVarInfo[] markers = slotLocals[..3];
            foreach (NativeVarInfo marker in markers)
            {
                AssertFrameGcSlot(gcSlotIdentity, marker);
            }
            AssertSafepointCovered(gcSlotIdentity, gcSlotRoot, markers);

            // Has a catch clause, so the JIT emits a try_table catch_ref that references the
            // imported restore-context exception tag.
            Assert.True(methods.Exists(method =>
                method.SignatureString.Contains("CatchException", StringComparison.Ordinal)));

            Assert.True(WasmR2RAssert.WasmIndexSpacesHaveExpectedEntries(webcilReader, out string indexDiagnostic), indexDiagnostic);
            Assert.True(
                WasmR2RAssert.MethodsShareFunctionDefinitionButRetainTableSlots(
                    reader,
                    "FoldableBodyOne",
                    "FoldableBodyTwo",
                    out string foldingDiagnostic),
                foldingDiagnostic);
            Assert.True(
                WasmR2RAssert.MethodsRetainDistinctFunctionDefinitionsAndTableSlots(
                    reader,
                    "CatchExceptionOne",
                    "CatchExceptionTwo",
                    out string funcletDiagnostic),
                funcletDiagnostic);

            static ReadyToRunMethod GetMethod(List<ReadyToRunMethod> methods, string name)
                => Assert.Single(methods, method => method.SignatureString.Contains(name, StringComparison.Ordinal));

            static RuntimeFunction GetRoot(ReadyToRunMethod method)
                => Assert.Single(method.RuntimeFunctions, runtimeFunction => runtimeFunction.DebugInfo is not null);

            static void AssertValidRecords(List<NativeVarInfo> records, WebcilImageReader.WasmFunctionInfo body)
            {
                foreach (NativeVarInfo record in records)
                {
                    Assert.True(
                        record.StartOffset < record.EndOffset,
                        $"Variable {record.VariableNumber} has an empty range [{record.StartOffset:X}, {record.EndOffset:X}).");
                    switch (record.VariableLocation.VarLocType)
                    {
                        case VarLocType.VLT_REG:
                            Assert.True(record.VariableLocation.Data1 >= WasmLocalRegisterBase);
                            GetWasmLocalType(body, record.VariableLocation.Data1 - WasmLocalRegisterBase);
                            break;
                        case VarLocType.VLT_STK:
                        case VarLocType.VLT_STK2:
                        case VarLocType.VLT_STK_BYREF:
                            Assert.Equal(WasmEncodedFrameBase, record.VariableLocation.Data1);
                            break;
                        default:
                            Assert.Fail($"Unexpected wasm variable location {record.VariableLocation.VarLocType}.");
                            break;
                    }
                }

                foreach (IGrouping<uint, NativeVarInfo> variable in records.GroupBy(record => record.VariableNumber))
                {
                    NativeVarInfo[] ranges = variable.OrderBy(record => record.StartOffset).ToArray();
                    for (int i = 1; i < ranges.Length; i++)
                    {
                        Assert.True(
                            ranges[i - 1].EndOffset <= ranges[i].StartOffset,
                            $"Variable {variable.Key} has overlapping ranges.");
                    }
                }
            }

            static NativeVarInfo AssertRegisterRecord(
                RuntimeFunction root,
                WebcilImageReader.WasmFunctionInfo body,
                VariableType variableType,
                int variableIndex,
                byte wasmType)
            {
                NativeVarInfo[] records = root.DebugInfo!.VariablesList
                    .Where(record => record.Variable.Type == variableType
                        && record.Variable.Index == variableIndex
                        && record.VariableLocation.VarLocType == VarLocType.VLT_REG)
                    .OrderBy(record => record.StartOffset)
                    .ToArray();
                Assert.NotEmpty(records);
                Assert.All(records, record => Assert.Equal(
                    wasmType,
                    GetWasmLocalType(body, record.VariableLocation.Data1 - WasmLocalRegisterBase)));
                return records[0];
            }

            static NativeVarInfo AssertStackRecord(
                RuntimeFunction root,
                VariableType variableType,
                int variableIndex,
                VarLocType locationType)
                => Assert.Single(root.DebugInfo!.VariablesList, record =>
                    record.Variable.Type == variableType
                    && record.Variable.Index == variableIndex
                    && record.VariableLocation.VarLocType == locationType);

            static NativeVarInfo AssertHomedParameter(
                RuntimeFunction root,
                WebcilImageReader.WasmFunctionInfo body,
                int parameterIndex,
                byte wasmType,
                VarLocType stackLocationType)
            {
                NativeVarInfo inLocal = AssertRegisterRecord(root, body, VariableType.Parameter, parameterIndex, wasmType);
                Assert.Equal(0u, inLocal.StartOffset);
                NativeVarInfo onFrame = AssertStackRecord(root, VariableType.Parameter, parameterIndex, stackLocationType);
                Assert.True(inLocal.EndOffset <= onFrame.StartOffset);
                return onFrame;
            }

            static byte GetWasmLocalType(WebcilImageReader.WasmFunctionInfo body, int localIndex)
            {
                if (localIndex < body.ParamTypes.Count)
                {
                    return body.ParamTypes[localIndex];
                }

                int remaining = localIndex - body.ParamTypes.Count;
                foreach ((uint count, byte valType) in body.Locals)
                {
                    if (remaining < count)
                    {
                        return valType;
                    }

                    remaining -= (int)count;
                }

                Assert.Fail($"Wasm local {localIndex} is not declared by the function.");
                return 0;
            }

            static void AssertReferencesFrameOffset(WebcilImageReader.WasmFunctionInfo body, int frameOffset)
            {
                // Look for a load or store whose memarg offset addresses the frame slot.
                const byte FirstMemoryAccess = 0x28;
                const byte LastMemoryAccess = 0x3E;
                ReadOnlySpan<byte> code = body.Image.AsSpan(body.InstructionOffset, body.InstructionLength);
                for (int i = 0; i < code.Length; i++)
                {
                    if (code[i] is >= FirstMemoryAccess and <= LastMemoryAccess
                        && TryReadUnsignedLeb128(code, i + 1, out _, out int offsetPosition)
                        && TryReadUnsignedLeb128(code, offsetPosition, out ulong memoryOffset, out _)
                        && memoryOffset == (ulong)frameOffset)
                    {
                        return;
                    }
                }

                Assert.Fail($"Expected a wasm load or store at frame offset 0x{frameOffset:X}.");
            }

            static bool TryReadUnsignedLeb128(ReadOnlySpan<byte> code, int position, out ulong value, out int next)
            {
                value = 0;
                for (int shift = 0; position < code.Length && shift < 64; shift += 7)
                {
                    byte b = code[position++];
                    value |= (ulong)(b & 0x7F) << shift;
                    if ((b & 0x80) == 0)
                    {
                        next = position;
                        return true;
                    }
                }

                next = position;
                return false;
            }

            static void AssertFrameGcSlot(ReadyToRunMethod method, NativeVarInfo record)
            {
                ILCompiler.Reflection.ReadyToRun.Cdac.CdacGcInfo gcInfo =
                    Assert.IsType<ILCompiler.Reflection.ReadyToRun.Cdac.CdacGcInfo>(method.GcInfo);
                Assert.Equal(0u, gcInfo.NumRegisters);
                ILCompiler.Reflection.ReadyToRun.Cdac.CdacGcSlot slot = Assert.Single(
                    gcInfo.Slots,
                    candidate => candidate.StackSlot?.SpOffset == record.VariableLocation.Data2);
                Assert.Equal(GcStackSlotBase.GC_FRAMEREG_REL, slot.StackSlot.Base);
            }

            static void AssertSafepointCovered(ReadyToRunMethod method, RuntimeFunction root, params NativeVarInfo[] records)
            {
                uint callILOffset = FindCallILOffset(method, "CollectAtGcSafepoint");
                DebugInfoBoundsEntry call = Assert.Single(
                    root.DebugInfo!.BoundsList,
                    bound => bound.ILOffset == callILOffset);
                Assert.All(records, record => Assert.True(
                    record.StartOffset <= call.NativeOffset && call.NativeOffset < record.EndOffset,
                    $"Variable {record.VariableNumber} range [{record.StartOffset:X}, {record.EndOffset:X}) does not cover the safepoint at {call.NativeOffset:X}."));
            }

            static uint FindCallILOffset(ReadyToRunMethod method, string calleeName)
            {
                const byte CallOpcode = 0x28;
                const int MethodDefTable = 0x06;
                byte[] il = GetMethodILBytes(method);
                System.Reflection.Metadata.MetadataReader metadata = method.ComponentReader.MetadataReader;
                int callOffset = -1;
                for (int i = 0; i + sizeof(int) < il.Length; i++)
                {
                    if (il[i] != CallOpcode)
                    {
                        continue;
                    }

                    int token = BitConverter.ToInt32(il, i + 1);
                    int row = token & 0xFFFFFF;
                    if ((token >> 24) != MethodDefTable || row == 0 || row > metadata.MethodDefinitions.Count)
                    {
                        continue;
                    }

                    MethodDefinitionHandle callee = System.Reflection.Metadata.Ecma335.MetadataTokens.MethodDefinitionHandle(row);
                    if (metadata.StringComparer.Equals(metadata.GetMethodDefinition(callee).Name, calleeName))
                    {
                        Assert.Equal(-1, callOffset);
                        callOffset = i;
                    }
                }

                Assert.True(callOffset >= 0, $"Expected a call to {calleeName}.");
                return (uint)callOffset;
            }

            static WebcilImageReader.WasmFunctionInfo ResolveWasmBody(
                ReadyToRunReader reader,
                WebcilImageReader webcilReader,
                RuntimeFunction runtimeFunction)
            {
                uint tableIndex = checked(reader.WasmMinFunctionTableIndex + (uint)runtimeFunction.Id);
                int functionIndex = webcilReader.GetFunctionIndexFromTableIndex(tableIndex);
                Assert.True(functionIndex >= 0, $"Could not resolve wasm table index {tableIndex} to a function body.");
                WebcilImageReader.WasmFunctionInfo? body = webcilReader.GetWasmFunctionBody(functionIndex);
                Assert.True(body is not null, $"Wasm function body {functionIndex} was not found.");
                return body.Value;
            }

            static byte[] GetMethodILBytes(ReadyToRunMethod method)
            {
                MethodDefinition methodDefinition =
                    method.ComponentReader.MetadataReader.GetMethodDefinition((MethodDefinitionHandle)method.MethodHandle);
                byte[]? ilBytes = null;
                method.ComponentReader.GetSectionData(
                    methodDefinition.RelativeVirtualAddress,
                    sectionData => ilBytes = MethodBodyBlock.Create(sectionData).GetILBytes());
                return Assert.IsType<byte[]>(ilBytes);
            }

            // The wasm JIT references the ABI well-known globals via maximally padded WASM_GLOBAL_INDEX_LEB
            // relocations that the R2R object writer must self-resolve to the fixed global
            // indices and shrink down to their minimal size. Verify the emitted code contains a correctly self-resolved 'global.get' for the
            // image base (1, materialized by static-data reads in SumStaticData) and the table base
            // (2, materialized by the try/finally funclet path in SumWithFinally). Each pattern encodes
            // the exact resolved index in its minimal form, so a regression in self-resolution changes
            // it (or makes crossgen2 throw while emitting the method). The stack-pointer well-known global
            // is passed to managed methods as a parameter in R2R, so it is not referenced via
            // 'global.get' here.
            const int ImageBaseGlobal = 1;
            const int TableBaseGlobal = 2;
            Assert.True(WasmR2RAssert.WasmImageContainsWellKnownGlobalGet(webcilReader, ImageBaseGlobal),
                "Expected a 'global.get' of the wasm image-base well-known global in the emitted code.");
            Assert.True(WasmR2RAssert.WasmImageContainsWellKnownGlobalGet(webcilReader, TableBaseGlobal),
                "Expected a 'global.get' of the wasm table-base well-known global in the emitted code.");
        }

        static void ValidateNone(ReadyToRunReader reader)
        {
            var webcilReader = Assert.IsType<WebcilImageReader>(reader.CompositeReader);
            Assert.False(WasmR2RAssert.WasmImageHasFunctionNameSection(webcilReader));
            Assert.False(File.Exists(Path.ChangeExtension(reader.Filename, ".symbols")));
        }

        static void ValidateSymbolMap(ReadyToRunReader reader)
        {
            var webcilReader = Assert.IsType<WebcilImageReader>(reader.CompositeReader);
            Assert.False(WasmR2RAssert.WasmImageHasFunctionNameSection(webcilReader));
            Assert.True(
                WasmR2RAssert.WasmSymbolMapHasExpectedFunctionNames(reader, out string diagnostic),
                diagnostic);
        }

        static void ValidateAll(ReadyToRunReader reader)
        {
            var webcilReader = Assert.IsType<WebcilImageReader>(reader.CompositeReader);
            Assert.True(WasmR2RAssert.WasmImageHasFunctionNameSection(webcilReader));
            Assert.True(
                WasmR2RAssert.WasmSymbolMapHasExpectedFunctionNames(reader, out string diagnostic),
                diagnostic);
        }
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    [InlineData("SelfMethodOne", "SelfMethodTwo")]
    [InlineData("WasmSelfForwarder.BeforeEvent", "WasmSelfForwarder.AfterEvent")]
    public void WasmSelfImportsAreNotFolded(string firstMethodName, string secondMethodName)
    {
        var module = new CompiledAssembly
        {
            AssemblyName = nameof(WasmSelfImportsAreNotFolded),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(WasmSelfImportsAreNotFolded),
            [
                new(nameof(WasmSelfImportsAreNotFolded), [new CrossgenAssembly(module)])
                {
                    Options = [Crossgen2Option.Optimize],
                    OutputFileExtension = ".wasm",
                    Validate = reader =>
                    {
                        Assert.True(
                            WasmR2RAssert.MethodsShareFunctionDefinitionButRetainTableSlots(
                                reader, "FoldableBodyOne", "FoldableBodyTwo", out string foldingDiagnostic),
                            foldingDiagnostic);
                        Assert.True(
                            WasmR2RAssert.MethodsRetainDistinctFunctionDefinitionsAndTableSlots(
                                reader, firstMethodName, secondMethodName, out string selfImportDiagnostic),
                            selfImportDiagnostic);
                    },
                },
            ]));
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    public void WasmDelegateConstructors()
    {
        var wasmDelegateConstructors = new CompiledAssembly
        {
            AssemblyName = nameof(WasmDelegateConstructors),
            SourceResourceNames = ["Webcil/WasmDelegateConstructors.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(WasmDelegateConstructors),
            [
                new(nameof(WasmDelegateConstructors), [new CrossgenAssembly(wasmDelegateConstructors)])
                {
                    OutputFileExtension = ".wasm",
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            Assert.Equal(WasmMachine.Wasm32, reader.Machine);

            var signatureFormattingOptions = new SignatureFormattingOptions();
            List<ReadyToRunImportSection.ImportSectionEntry> importEntries = reader.ImportSections
                .Where(section => section.Entries is not null)
                .SelectMany(section => section.Entries)
                .ToList();
            List<string> importSignatures = importEntries
                .Where(entry => entry.Signature is not null)
                .Select(entry => entry.Signature!.ToString(signatureFormattingOptions))
                .ToList();
            string diagnostic = string.Join(Environment.NewLine, importSignatures);

            Assert.DoesNotContain(importEntries, entry => entry.Signature?.FixupKind == ReadyToRunFixupKind.DelegateCtor);
            Assert.True(
                importSignatures.Any(signature => signature.Contains("System.Delegate.DelegateConstruct(", StringComparison.Ordinal)),
                diagnostic);
            Assert.True(
                importSignatures.Any(signature => signature.Contains("System.Delegate.CtorClosed(", StringComparison.Ordinal)),
                diagnostic);
        }
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    public void WasmVirtualDispatch()
    {
        var wasmVirtualDispatch = new CompiledAssembly
        {
            AssemblyName = nameof(WasmVirtualDispatch),
            SourceResourceNames = ["Webcil/WasmVirtualDispatch.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(WasmVirtualDispatch),
            [
                new(nameof(WasmVirtualDispatch), [new CrossgenAssembly(wasmVirtualDispatch)])
                {
                    OutputFileExtension = ".wasm",
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            Assert.Equal(WasmMachine.Wasm32, reader.Machine);

            ReadOnlySpan<byte> image = reader.Image;
            IEnumerable<ReadyToRunImportSection.ImportSectionEntry> importEntries =
                reader.ImportSections
                    .Where(section => section.Entries is not null)
                    .SelectMany(section => section.Entries);
            var signatureFormattingOptions = new SignatureFormattingOptions();

            // Verify that eligible version-resilient callvirt sites use dispatch imports. This covers
            // virtual and nonvirtual methods, methods on generic types, runtime-context lookups, and
            // distinct Wasm calling convention shapes.
            ReadyToRunImportSection dispatchImports = Assert.Single(
                reader.ImportSections,
                section => section.Type == ReadyToRunImportSectionType.StubDispatch &&
                    section.EntrySize == sizeof(uint) &&
                    section.Entries.Any(entry => entry.Signature?.ToString(signatureFormattingOptions)
                        .Contains("WasmVirtualDispatchBase.Transform", StringComparison.Ordinal) == true));
            Assert.Equal(7, dispatchImports.Entries.Count);

            List<string> dispatchSignatures = dispatchImports.Entries
                .Select(entry => entry.Signature.ToString(signatureFormattingOptions))
                .ToList();
            Assert.Contains(dispatchSignatures, signature =>
                signature.Contains("WasmVirtualDispatchBase.Transform", StringComparison.Ordinal));
            Assert.Equal(2, dispatchSignatures.Count(signature =>
                signature.Contains("WasmGenericVirtualDispatchBase", StringComparison.Ordinal)));
            Assert.Contains(dispatchSignatures, signature =>
                signature.Contains("WasmCallingConventionDispatchBase.TransformPointer", StringComparison.Ordinal));
            Assert.Contains(dispatchSignatures, signature =>
                signature.Contains("WasmCallingConventionDispatchBase.TransformStruct", StringComparison.Ordinal));
            Assert.Contains(dispatchSignatures, signature =>
                signature.Contains("System.Object.ToString", StringComparison.Ordinal));
            Assert.Contains(dispatchSignatures, signature =>
                signature.Contains("System.Collections.Generic.List", StringComparison.Ordinal) &&
                signature.Contains("get_Count", StringComparison.Ordinal));
            Assert.DoesNotContain(dispatchSignatures, signature =>
                signature.Contains("WasmGenericMethodDispatchBase.Transform", StringComparison.Ordinal));

            // Verify that dispatch imports reuse delay-load code from a regular method import when
            // their rich import-thunk signatures are identical.
            ReadyToRunImportSection methodImports = Assert.Single(
                reader.ImportSections,
                section => section.Type == ReadyToRunImportSectionType.StubDispatch &&
                    section.EntrySize == sizeof(uint) &&
                    section.Entries.Any(entry => entry.Signature?.ToString(signatureFormattingOptions)
                        .Contains("WasmVirtualDispatchBase.DirectTransform", StringComparison.Ordinal) == true));
            ReadyToRunImportSection.ImportSectionEntry methodImport = Assert.Single(
                methodImports.Entries,
                entry => entry.Signature?.ToString(signatureFormattingOptions)
                    .Contains("WasmVirtualDispatchBase.DirectTransform", StringComparison.Ordinal) == true);
            uint methodImportThunk = GetImportThunkTableIndex(reader, methodImport);
            Assert.All(
                dispatchImports.Entries.Where(entry =>
                {
                    string? signature = entry.Signature?.ToString(signatureFormattingOptions);
                    return signature?.Contains(".Transform(", StringComparison.Ordinal) == true ||
                        signature?.Contains("TransformPointer", StringComparison.Ordinal) == true;
                }),
                entry => Assert.Equal(methodImportThunk, GetImportThunkTableIndex(reader, entry)));

            // Verify that virtual dispatch thunks are registered by their canonical Wasm signatures.
            // ABI-equivalent managed signatures share Viiiii, while ToString requires Viiii.
            ReadyToRunImportSection.ImportSectionEntry injectStringThunks = Assert.Single(
                importEntries,
                entry => entry.Signature?.FixupKind == ReadyToRunFixupKind.InjectStringThunks);

            int offset = injectStringThunks.GetSignatureOffset(reader);
            Assert.Equal((byte)ReadyToRunFixupKind.InjectStringThunks, image[offset++]);

            ReadOnlySpan<byte> thunkKey = "Viiiii"u8;
            ReadOnlySpan<byte> toStringThunkKey = "Viiii"u8;
            int matchingThunkKeyCount = 0;
            int virtualThunkKeyCount = 0;
            int toStringThunkKeyCount = 0;
            while (image[offset] != 0)
            {
                int terminator = image[offset..].IndexOf((byte)0);
                Assert.True(terminator >= 0, "Unterminated InjectStringThunks key.");
                ReadOnlySpan<byte> candidateKey = image.Slice(offset, terminator);
                if (candidateKey[0] == (byte)'V')
                {
                    virtualThunkKeyCount++;
                    if (candidateKey.SequenceEqual(thunkKey))
                    {
                        matchingThunkKeyCount++;
                    }
                    else if (candidateKey.SequenceEqual(toStringThunkKey))
                    {
                        toStringThunkKeyCount++;
                    }
                    else
                    {
                        Assert.Fail($"Unexpected virtual dispatch thunk key '{System.Text.Encoding.UTF8.GetString(candidateKey)}'.");
                    }
                }

                offset += terminator + 1 + sizeof(uint);
            }

            Assert.Equal(2, virtualThunkKeyCount);
            Assert.Equal(1, matchingThunkKeyCount);
            Assert.Equal(1, toStringThunkKeyCount);

            static uint GetImportThunkTableIndex(
                ReadyToRunReader reader,
                ReadyToRunImportSection.ImportSectionEntry entry)
            {
                int portableEntrypointOffset = reader.GetOffset(checked((int)entry.Section));
                return BinaryPrimitives.ReadUInt32LittleEndian(reader.Image.AsSpan(portableEntrypointOffset, sizeof(uint)));
            }
        }
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.SupportsVectorT))]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void VectorLayoutChecksRespectTargetAndVersionBubble(bool composite, bool targetAllowsRuntimeCodeGeneration)
    {
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(VectorLayoutChecksRespectTargetAndVersionBubble),
            SourceResourceNames = ["Webcil/WasmSimdModule.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(VectorLayoutChecksRespectTargetAndVersionBubble),
            [
                new(nameof(VectorLayoutChecksRespectTargetAndVersionBubble), [new CrossgenAssembly(input)])
                {
                    Options = composite ? [Crossgen2Option.Composite, Crossgen2Option.Optimize] : [Crossgen2Option.Optimize],
                    AdditionalArgs =
                    [
                        "--target-allows-runtime-code-generation", targetAllowsRuntimeCodeGeneration ? "true" : "false",
                        .. composite ? new[] { "--unrooted-input-file-paths", TestPaths.SystemPrivateCoreLibPath } : [],
                    ],
                    OutputFileExtension = TestPaths.IsWasmTarget ? ".wasm" : ".dll",
                    Validate = reader =>
                    {
                        List<ReadyToRunMethod> methods = R2RAssert.GetAllMethods(reader);
                        foreach (string name in new[]
                        {
                            "EchoVectorT", "CallEchoVectorT", "EchoWrappedVectorT", "CallEchoWrappedVectorT",
                            "EchoVectorPair", "EchoVectorTriple",
                        })
                        {
                            ReadyToRunMethod method = Assert.Single(methods,
                                method => method.SignatureString.Contains($".{name}(", StringComparison.Ordinal));
                            IReadOnlyList<FixupCell> fixups = method.Fixups ?? Array.Empty<FixupCell>();
                            bool needsCheck = targetAllowsRuntimeCodeGeneration ||
                                (!composite && name is "EchoVectorPair" or "EchoVectorTriple");
                            if (name is "CallEchoVectorT" or "CallEchoWrappedVectorT")
                            {
                                Assert.DoesNotContain(fixups,
                                    fixup => fixup.Signature.FixupKind == ReadyToRunFixupKind.MethodEntry_ReadyToRun);
                            }
                            if (needsCheck)
                            {
                                Assert.Contains(fixups, fixup => fixup.Signature.FixupKind == ReadyToRunFixupKind.Check_TypeLayout);
                            }
                            else
                            {
                                Assert.DoesNotContain(fixups, fixup => fixup.Signature.FixupKind == ReadyToRunFixupKind.Check_TypeLayout);
                            }
                        }
                    },
                },
            ]));
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    public void WasmSimdModule()
    {
        var wasmSimdModule = new CompiledAssembly
        {
            AssemblyName = nameof(WasmSimdModule),
            SourceResourceNames = ["Webcil/WasmSimdModule.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(WasmSimdModule),
            [
                new(nameof(WasmSimdModule), [new CrossgenAssembly(wasmSimdModule)])
                {
                    OutputFileExtension = ".wasm",
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            var webcilReader = Assert.IsType<WebcilImageReader>(reader.CompositeReader);
            Assert.True(webcilReader.IsWasmWrapped);
            Assert.Equal(WasmMachine.Wasm32, reader.Machine);

            List<ReadyToRunMethod> methods = R2RAssert.GetAllMethods(reader);

            // Each method's compiled body must actually use the wasm v128 (0x7B) valtype for its
            // Vector128<int> parameter, and for its return when it returns one. A regression that
            // reverts to the by-ref i32 ABI would produce no v128 in the signature at all.
            const byte WasmV128 = 0x7B;

            // (method name, expects v128 return). All take a v128-classified value by value (a
            // Vector128<int>, a 128-bit Vector<int>, or a single-field struct wrapping one); Store
            // returns void (its 'ref Vector128<int>' destination is an i32 pointer).
            foreach ((string name, bool expectsV128Return) in
                     new[]
                     {
                         ("Echo", true), ("ThroughLocal", true), ("Store", false), ("CallEcho", true),
                         ("EchoVectorT", true), ("CallEchoVectorT", true),
                         ("EchoWrapped", true), ("CallEchoWrapped", true),
                         ("EchoWrappedVectorT", true), ("CallEchoWrappedVectorT", true),
                     })
            {
                ReadyToRunMethod method = Assert.Single(
                    methods, m => m.SignatureString.Contains($".{name}(", StringComparison.Ordinal));

                WebcilImageReader.WasmFunctionInfo body = ResolveWasmBody(reader, webcilReader, method);

                Assert.True(
                    body.ParamTypes.Count(b => b == WasmV128) == 1,
                    $"'{name}' should have exactly one wasm v128 parameter; params were {Format(body.ParamTypes)}.");
                Assert.True(
                    body.ResultTypes.Contains(WasmV128) == expectsV128Return,
                    $"'{name}' v128 return expectation was {expectsV128Return}; results were {Format(body.ResultTypes)}.");
            }

            static string Format(IReadOnlyList<byte> valTypes) =>
                $"[{string.Join(",", valTypes.Select(b => $"0x{b:X2}"))}]";
        }
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    public void WasmCompositeModule()
    {
        var compositeLib = new CompiledAssembly
        {
            AssemblyName = "CompositeLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/CompositeLib.cs"],
        };
        var wasmCompositeModule = new CompiledAssembly
        {
            AssemblyName = nameof(WasmCompositeModule),
            SourceResourceNames = ["CrossModuleInlining/CompositeBasic.cs"],
            References = [compositeLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(WasmCompositeModule),
            [
                new(nameof(WasmCompositeModule),
                [
                    new CrossgenAssembly(compositeLib),
                    new CrossgenAssembly(wasmCompositeModule),
                ])
                {
                    OutputFileExtension = ".wasm",
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            // A composite Webcil image has no ILLibrary flag in its COR header, and Webcil has no
            // export table to publish an RTR_HEADER export, so the ReadyToRun header has to be
            // found through the CLI header's ManagedNativeHeader directory.
            var webcilReader = Assert.IsType<WebcilImageReader>(reader.CompositeReader);
            Assert.True(webcilReader.IsWasmWrapped);
            Assert.True(reader.Composite);
            Assert.True(R2RAssert.HasManifestRef(reader, "CompositeLib", out string diag), diag);
            ReadyToRunSection section = reader.ReadyToRunHeader.Sections.Values.First();
            int payloadOffset = reader.GetOffset(section.RelativeVirtualAddress) - section.RelativeVirtualAddress;
            Assert.Equal(0, payloadOffset & 0xF);

            WasmR2RAssert.AssertWebcilSegmentLayout(webcilReader, isComponentStub: false);

            foreach (string assemblyName in new[] { "CompositeLib", nameof(WasmCompositeModule) })
            {
                string componentPath = Path.Combine(
                    Path.GetDirectoryName(reader.Filename)!,
                    assemblyName + ".wasm");
                Assert.True(File.Exists(componentPath), $"Component image not found: {componentPath}");

                var componentReader = new WebcilImageReader(File.ReadAllBytes(componentPath));
                WasmR2RAssert.AssertWebcilSegmentLayout(componentReader, isComponentStub: true);

                IAssemblyMetadata metadata = componentReader.GetStandaloneAssemblyMetadata();
                Assert.NotNull(metadata);
                Assert.Equal(
                    assemblyName,
                    metadata.MetadataReader.GetString(metadata.MetadataReader.GetAssemblyDefinition().Name));
            }
        }
    }

    [Theory]
    [InlineData(0, "PC")]
    [InlineData(2, "ambient SP")]
    [InlineData(3, "$0")]
    [InlineData(4, "$1")]
    [InlineData(0x2000_0002, "$536870911")]
    [InlineData(-1, "Unknown '-1'")]
    public void WasmDebugRegisterIsDecoded(int register, string expected)
    {
        Assert.Equal(expected, DebugInfo.GetPlatformSpecificRegister(WasmMachine.Wasm32, register));
    }

    private static WebcilImageReader.WasmFunctionInfo ResolveWasmBody(
        ReadyToRunReader reader, WebcilImageReader webcilReader, ReadyToRunMethod method)
    {
        uint tableIndex = checked(reader.WasmMinFunctionTableIndex + (uint)method.EntryPointRuntimeFunctionId);
        int functionIndex = webcilReader.GetFunctionIndexFromTableIndex(tableIndex);
        Assert.True(functionIndex >= 0, $"Could not resolve wasm table index {tableIndex} to a function body.");

        WebcilImageReader.WasmFunctionInfo? body = webcilReader.GetWasmFunctionBody(functionIndex);
        Assert.True(body is not null, $"Wasm function body {functionIndex} was not found.");
        return body.Value;
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void RuntimeFunctionsSectionSizeExcludesSentinel()
    {
        var lib = new CompiledAssembly
        {
            AssemblyName = nameof(RuntimeFunctionsSectionSizeExcludesSentinel),
            SourceResourceNames = ["ThumbBit/HotColdSplitting.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(RuntimeFunctionsSectionSizeExcludesSentinel),
            [
                new(nameof(RuntimeFunctionsSectionSizeExcludesSentinel), [new CrossgenAssembly(lib)])
                {
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            Assert.True(reader.ReadyToRunHeader.Sections.TryGetValue(
                ReadyToRunSectionType.RuntimeFunctions, out ReadyToRunSection section));

            // The header entry records the runtime-functions table size *excluding* the trailing
            // 0xffffffff sentinel word. Each entry is 12 bytes on x64 and 8 bytes on other targets.
            int entrySize = reader.Machine == Machine.Amd64 ? 12 : 8;
            Assert.True(section.Size > 0, "RuntimeFunctions section should not be empty");
            Assert.True(
                section.Size % entrySize == 0,
                $"RuntimeFunctions section size {section.Size} is not a multiple of entry size {entrySize} (machine: {reader.Machine}); remainder {section.Size % entrySize} suggests the trailing sentinel was included.");
        }
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsArmTarget))]
    public void ArmThumbBitRelocationTargets()
    {
        var inlineableLib = new CompiledAssembly
        {
            AssemblyName = "InlineableLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/InlineableLib.cs"],
        };
        var exceptionHandling = new CompiledAssembly
        {
            AssemblyName = nameof(ArmThumbBitRelocationTargets),
            SourceResourceNames = ["CrossModuleInlining/ExceptionHandling.cs"],
            References = [inlineableLib],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(ArmThumbBitRelocationTargets),
            [
                new(nameof(ArmThumbBitRelocationTargets),
                [
                    new CrossgenAssembly(exceptionHandling),
                    new CrossgenAssembly(inlineableLib) { Kind = Crossgen2InputKind.Reference },
                ])
                {
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasExpectedArmThumbBitTargets(reader, out diag), diag);
        }
    }

    // JitStressProcedureSplitting is only available in Debug/Checked JIT builds.
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotReleaseCoreCLR), nameof(TestPaths.IsArmTarget))]
    public void ArmThumbBitHotColdRuntimeFunctions()
    {
        var hotColdSplitting = new CompiledAssembly
        {
            AssemblyName = nameof(ArmThumbBitHotColdRuntimeFunctions),
            SourceResourceNames = ["ThumbBit/HotColdSplitting.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(ArmThumbBitHotColdRuntimeFunctions),
            [
                new(nameof(ArmThumbBitHotColdRuntimeFunctions), [new CrossgenAssembly(hotColdSplitting)])
                {
                    Options =
                    [
                        Crossgen2Option.Optimize,
                        Crossgen2Option.HotColdSplitting,
                    ],
                    AdditionalArgs =
                    [
                        "--codegenopt",
                        "JitStressProcedureSplitting=1",
                    ],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasExpectedArmHotColdRuntimeFunctionTargets(reader, out diag), diag);
        }
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    [InlineData(false)]
    [InlineData(true)]
    public void TransitiveReferences(bool stripInliningInfo)
    {
        var externalLib = new CompiledAssembly()
        {
            AssemblyName = "ExternalLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/ExternalLib.cs"],
        };
        var inlineableLibTransitive = new CompiledAssembly()
        {
            AssemblyName = "InlineableLibTransitive",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/InlineableLibTransitive.cs"],
            References = [externalLib]
        };
        var transitiveReferences = new CompiledAssembly()
        {
            AssemblyName = "TransitiveReferences",
            SourceResourceNames = ["CrossModuleInlining/TransitiveReferences.cs"],
            References = [inlineableLibTransitive, externalLib]
        };
        new R2RTestRunner(_output).Run(new R2RTestCase(nameof(TransitiveReferences),
            [
                new("TransitiveReferences", [
                        new CrossgenAssembly(transitiveReferences),
                        new CrossgenAssembly(externalLib) { Kind = Crossgen2InputKind.Reference },
                        new CrossgenAssembly(inlineableLibTransitive)
                        {
                            Kind = Crossgen2InputKind.Reference,
                            Options = [Crossgen2AssemblyOption.CrossModuleOptimization],
                        },
                ])
                {
                    AdditionalArgs = stripInliningInfo ? ["--strip-inlining-info"] : [],
                    Validate = reader =>
                    {
                        string diag;
                        Assert.True(R2RAssert.HasManifestRef(reader, "InlineableLibTransitive", out diag), diag);
                        Assert.True(R2RAssert.HasManifestRef(reader, "ExternalLib", out diag), diag);
                        Assert.True(R2RAssert.HasFixupKindOnMethod(reader, ReadyToRunFixupKind.Check_IL_Body, "TestTransitiveValue", out diag), diag);
                        Assert.Equal(!stripInliningInfo, reader.ReadyToRunHeader.Sections.ContainsKey(ReadyToRunSectionType.CrossModuleInlineInfo));
                        if (!stripInliningInfo)
                        {
                            Assert.True(R2RAssert.HasCrossModuleInlinedMethod(reader, "TestTransitiveValue", "GetExternalValue", out diag), diag);
                        }
                    },
                },
            ]));
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void AsyncCrossModuleInlining()
    {
        var asyncInlineableLib = new CompiledAssembly
        {
            AssemblyName = "AsyncInlineableLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/AsyncInlineableLib.cs"],
        };
        var asyncCrossModuleInlining = new CompiledAssembly
        {
            AssemblyName = nameof(AsyncCrossModuleInlining),
            SourceResourceNames = ["CrossModuleInlining/AsyncMethods.cs"],
            References = [asyncInlineableLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(AsyncCrossModuleInlining),
            [
                new(nameof(AsyncCrossModuleInlining),
                [
                    new CrossgenAssembly(asyncCrossModuleInlining),
                    new CrossgenAssembly(asyncInlineableLib)
                    {
                        Kind = Crossgen2InputKind.Reference,
                        Options = [Crossgen2AssemblyOption.CrossModuleOptimization],
                    },
                ])
                {
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasManifestRef(reader, "AsyncInlineableLib", out diag), diag);
            Assert.True(R2RAssert.HasCrossModuleInlinedMethod(reader, "TestAsyncInline", "GetValueAsync", out diag), diag);
        }
    }

    /// <summary>
    /// Tests inlining the async variant of a synchronous task-returning method from an --opt-cross-module
    /// library into runtime-async code. The variant's IL is rewritten so that its tokens refer to the
    /// mutable module, so they must be resolved there rather than in the library's own metadata.
    /// </summary>
    [Fact]
    public void AsyncVariantCrossModuleInlining()
    {
        var asyncVariantInlineeLib = new CompiledAssembly
        {
            AssemblyName = "AsyncVariantInlineeLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/AsyncVariantInlineeLib.cs"],
            Features = { RuntimeAsyncFeature },
        };
        var consumer = new CompiledAssembly
        {
            AssemblyName = "AsyncVariantInlineeConsumer",
            SourceResourceNames = ["CrossModuleInlining/AsyncVariantInlineeConsumer.cs"],
            References = [asyncVariantInlineeLib],
            Features = { RuntimeAsyncFeature },
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(AsyncVariantCrossModuleInlining),
            [
                new(consumer.AssemblyName,
                [
                    new CrossgenAssembly(consumer),
                    new CrossgenAssembly(asyncVariantInlineeLib)
                    {
                        Kind = Crossgen2InputKind.Reference,
                        Options = [Crossgen2AssemblyOption.CrossModuleOptimization],
                    },
                ])
                {
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasManifestRef(reader, "AsyncVariantInlineeLib", out diag), diag);
            Assert.True(R2RAssert.HasCrossModuleInlinedMethod(reader, "AwaitInlined", "GetValueTask", out diag), diag);
            Assert.True(R2RAssert.HasCrossModuleInlinedMethod(reader, "AwaitInlined", "GetCanceledOrValue", out diag), diag);
        }
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void CompositeBasic()
    {
        var compositeLib = new CompiledAssembly
        {
            AssemblyName = "CompositeLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/CompositeLib.cs"],
        };
        var compositeBasic = new CompiledAssembly
        {
            AssemblyName = nameof(CompositeBasic),
            SourceResourceNames = ["CrossModuleInlining/CompositeBasic.cs"],
            References = [compositeLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(CompositeBasic),
            [
                new(nameof(CompositeBasic),
                [
                    new CrossgenAssembly(compositeLib),
                    new CrossgenAssembly(compositeBasic),
                ])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasManifestRef(reader, "CompositeLib", out diag), diag);
        }
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void CompositeManifestAssemblyMvidsAreAligned()
    {
        var compositeLib = new CompiledAssembly
        {
            AssemblyName = "MvidCompositeLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/CompositeLib.cs"],
        };
        var compositeMain = new CompiledAssembly
        {
            AssemblyName = nameof(CompositeManifestAssemblyMvidsAreAligned),
            SourceResourceNames = ["CrossModuleInlining/CompositeBasic.cs"],
            References = [compositeLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(CompositeManifestAssemblyMvidsAreAligned),
            [
                new(nameof(CompositeManifestAssemblyMvidsAreAligned),
                [
                    new CrossgenAssembly(compositeLib),
                    new CrossgenAssembly(compositeMain),
                ])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.ManifestAssemblyMvidsTableIsAligned(reader, out diag), diag);
        }
    }

    /// <summary>
    /// Requires a Windows host for <c>--pdb</c> (see <see cref="TestPaths.IsWindowsHost"/>), and a
    /// Windows target because the padding being verified is in the composite PE image.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsWindowsHost), nameof(TestPaths.IsWindowsTarget))]
    public void CompositeManifestAssemblyMvidsArePaddedWhenPdbPresent()
    {
        var compositeLib = new CompiledAssembly
        {
            AssemblyName = "MvidCompositeLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/CompositeLib.cs"],
        };
        var compositeMain = new CompiledAssembly
        {
            AssemblyName = nameof(CompositeManifestAssemblyMvidsArePaddedWhenPdbPresent),
            SourceResourceNames = ["CrossModuleInlining/CompositeBasic.cs"],
            References = [compositeLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(CompositeManifestAssemblyMvidsArePaddedWhenPdbPresent),
            [
                new(nameof(CompositeManifestAssemblyMvidsArePaddedWhenPdbPresent),
                [
                    new CrossgenAssembly(compositeLib),
                    new CrossgenAssembly(compositeMain),
                ])
                {
                    // --pdb creates an odd-sized debug directory section that exposes the MVID table
                    // misalignment bug. The odd size derives from the composite output name length, so
                    // renaming this test can shift the table back onto a 4-byte boundary and silently
                    // neutralize the regression coverage; verify it still misaligns without the fix if
                    // the name changes.
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    AdditionalArgs = ["--pdb"],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.ManifestAssemblyMvidsTableIsAligned(reader, out diag), diag);
        }
    }

    /// <summary>
    /// Regression test for an ARM32 alignment fault (SIGBUS / BUS_ADRALN) when loading a composite
    /// Ready-to-Run image. The manifest metadata root (STORAGESIGNATURE/STORAGEHEADER/STORAGESTREAM)
    /// and the component assembly table (READYTORUN_COMPONENT_ASSEMBLIES_ENTRY) are packed arrays of
    /// DWORD fields that the runtime reads in place, so their sections must start on a 4-byte
    /// boundary. When they landed on an unaligned RVA the runtime faulted on ARM32 (which does not
    /// permit unaligned multi-word loads) during coreclr_initialize; x64/arm64 tolerated it.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void CompositeManifestSectionsAreAligned()
    {
        var compositeLib = new CompiledAssembly
        {
            AssemblyName = "CompositeLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/CompositeLib.cs"],
        };
        var compositeMain = new CompiledAssembly
        {
            AssemblyName = nameof(CompositeManifestSectionsAreAligned),
            SourceResourceNames = ["CrossModuleInlining/CompositeBasic.cs"],
            References = [compositeLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(CompositeManifestSectionsAreAligned),
            [
                new(nameof(CompositeManifestSectionsAreAligned),
                [
                    new CrossgenAssembly(compositeLib),
                    new CrossgenAssembly(compositeMain),
                ])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.CompositeManifestSectionsAreAligned(reader, out diag), diag);
        }
    }

    /// <summary>
    /// Complements <see cref="CompositeManifestSectionsAreAligned"/> using the same trigger as the
    /// MVID-table test: --pdb emits an odd-sized debug directory section that shifts the manifest
    /// sections off a 4-byte boundary without the fix. Requires a Windows host for <c>--pdb</c>
    /// (see <see cref="TestPaths.IsWindowsHost"/>), and a Windows target because the padding being
    /// verified is in the composite PE image.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsWindowsHost), nameof(TestPaths.IsWindowsTarget))]
    public void CompositeManifestSectionsArePaddedWhenPdbPresent()
    {
        var compositeLib = new CompiledAssembly
        {
            AssemblyName = "CompositeLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/CompositeLib.cs"],
        };
        var compositeMain = new CompiledAssembly
        {
            AssemblyName = nameof(CompositeManifestSectionsArePaddedWhenPdbPresent),
            SourceResourceNames = ["CrossModuleInlining/CompositeBasic.cs"],
            References = [compositeLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(CompositeManifestSectionsArePaddedWhenPdbPresent),
            [
                new(nameof(CompositeManifestSectionsArePaddedWhenPdbPresent),
                [
                    new CrossgenAssembly(compositeLib),
                    new CrossgenAssembly(compositeMain),
                ])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    AdditionalArgs = ["--pdb"],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.CompositeManifestSectionsAreAligned(reader, out diag), diag);
        }
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void RuntimeAsyncMethodEmission()
    {
        var runtimeAsyncMethodEmission = new CompiledAssembly
        {
            AssemblyName = nameof(RuntimeAsyncMethodEmission),
            SourceResourceNames =
            [
                "RuntimeAsync/BasicAsyncEmission.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(RuntimeAsyncMethodEmission),
            [
                new(nameof(RuntimeAsyncMethodEmission), [new CrossgenAssembly(runtimeAsyncMethodEmission)])
                {
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasAsyncVariant(reader, "SimpleAsyncMethod", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "AsyncVoidReturn", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "ValueTaskMethod", out diag), diag);
        }
    }

    /// <summary>
    /// #129813 / PR #129884: crossgen2 --strip-il-bodies must preserve the IL of non-async
    /// Task/ValueTask-returning methods, which is needed to compile the runtime-async variant.
    /// It must also strip a non-async Task-returning method whose async variant has already been
    /// compiled, since the IL is no longer needed at runtime.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void RuntimeAsyncStripILBodiesPreservesTaskReturningIL()
    {
        var stripILBodies = new CompiledAssembly
        {
            AssemblyName = nameof(RuntimeAsyncStripILBodiesPreservesTaskReturningIL),
            SourceResourceNames =
            [
                "RuntimeAsync/StripILBodies.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(RuntimeAsyncStripILBodiesPreservesTaskReturningIL),
            [
                new(nameof(RuntimeAsyncStripILBodiesPreservesTaskReturningIL), [new CrossgenAssembly(stripILBodies)])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize, Crossgen2Option.StripILBodies],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;

            string componentFile = Path.Combine(
                Path.GetDirectoryName(reader.Filename)!,
                nameof(RuntimeAsyncStripILBodiesPreservesTaskReturningIL) + ".dll");

            Assert.True(R2RAssert.MethodILIsPresent(componentFile, "StripILBodies", "SyncTaskOfTForwarder", out diag), diag);
            Assert.True(R2RAssert.MethodILIsPresent(componentFile, "StripILBodies", "SyncValueTaskOfTForwarder", out diag), diag);
            Assert.True(R2RAssert.MethodILIsPresent(componentFile, "StripILBodies", "SyncTaskForwarder", out diag), diag);
            Assert.True(R2RAssert.MethodILIsPresent(componentFile, "StripILBodies", "SyncValueTaskForwarder", out diag), diag);

            Assert.True(R2RAssert.MethodILIsPresent(componentFile, "StripILBodies", "GenericIdentity", out diag), diag);
            Assert.True(R2RAssert.MethodILIsPresent(componentFile, "GenericHolder`1", "MethodOnGenericType", out diag), diag);

            Assert.True(R2RAssert.MethodILIsStripped(componentFile, "StripILBodies", "PlainStrippableMethod", out diag), diag);
            Assert.True(R2RAssert.MethodILIsStripped(componentFile, "StripILBodies", "ComputeTag", out diag), diag);
            Assert.True(R2RAssert.MethodILIsStripped(componentFile, "StripILBodies", "Root", out diag), diag);
            Assert.True(R2RAssert.MethodILIsStripped(componentFile, "StripILBodies", "UsesRuntimeCheckedInstructionSet", out diag), diag);

            Assert.True(R2RAssert.MethodILIsStripped(componentFile, "StripILBodies", "AsyncTaskMethod", out diag), diag);
            Assert.True(R2RAssert.MethodILIsStripped(componentFile, "StripILBodies", "AsyncValueTaskMethod", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "AsyncTaskMethod", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "AsyncValueTaskMethod", out diag), diag);

            Assert.True(R2RAssert.HasAsyncVariant(reader, "SyncTaskWithCompiledAsyncVariant", out diag), diag);
            Assert.True(R2RAssert.MethodILIsStripped(componentFile, "StripILBodies", "SyncTaskWithCompiledAsyncVariant", out diag), diag);
        }
    }

    /// <summary>
    /// --strip-il-bodies only applies to composite component assemblies, so crossgen2 must
    /// reject it for a non-composite compile instead of crashing.
    /// </summary>
    [Fact]
    public void NonCompositeStripILBodiesIsRejected()
    {
        var stripILBodies = new CompiledAssembly
        {
            AssemblyName = nameof(NonCompositeStripILBodiesIsRejected),
            SourceResourceNames =
            [
                "RuntimeAsync/StripILBodies.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
        };

        var ex = Assert.ThrowsAny<XunitException>(() => new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(NonCompositeStripILBodiesIsRejected),
            [
                new(nameof(NonCompositeStripILBodiesIsRejected), [new CrossgenAssembly(stripILBodies)])
                {
                    Options = [Crossgen2Option.Optimize, Crossgen2Option.StripILBodies],
                },
            ])));

        Assert.Contains("--strip-il-bodies requires --composite", ex.Message);
        Assert.DoesNotContain(nameof(NullReferenceException), ex.Message);
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsIosArm64Target))]
    public void AppleMobileStripILBodiesUsesFixedInstructionSet()
    {
        var stripILBodies = new CompiledAssembly
        {
            AssemblyName = nameof(AppleMobileStripILBodiesUsesFixedInstructionSet),
            SourceResourceNames =
            [
                "RuntimeAsync/StripILBodies.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(AppleMobileStripILBodiesUsesFixedInstructionSet),
            [
                new(nameof(AppleMobileStripILBodiesUsesFixedInstructionSet), [new CrossgenAssembly(stripILBodies)])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize, Crossgen2Option.StripILBodies],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string componentFile = Path.Combine(
                Path.GetDirectoryName(reader.Filename)!,
                nameof(AppleMobileStripILBodiesUsesFixedInstructionSet) + ".dll");

            Assert.True(R2RAssert.MethodILIsStripped(componentFile, "StripILBodies", "PlainStrippableMethod", out string diag), diag);
            Assert.True(R2RAssert.MethodILIsStripped(componentFile, "StripILBodies", "UsesRuntimeCheckedInstructionSet", out diag), diag);
            Assert.False(
                R2RAssert.HasFixupKindOnMethod(
                    reader,
                    ReadyToRunFixupKind.Check_InstructionSetSupport,
                    ".UsesRuntimeCheckedInstructionSet(",
                    out diag),
                diag);
            Assert.True(R2RAssert.EagerInstructionSetSupportHasNoUnsupportedEntries(reader, out diag), diag);
        }
    }

    /// <summary>
    /// PR #123643: Async methods capturing GC refs across await points
    /// produce ContinuationLayout fixups encoding the GC ref map.
    /// PR #124203: Resumption stubs for methods with suspension points.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void RuntimeAsyncContinuationLayout()
    {
        var runtimeAsyncContinuationLayout = new CompiledAssembly
        {
            AssemblyName = nameof(RuntimeAsyncContinuationLayout),
            SourceResourceNames =
            [
                "RuntimeAsync/AsyncWithContinuation.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(RuntimeAsyncContinuationLayout),
            [
                new(nameof(RuntimeAsyncContinuationLayout), [new CrossgenAssembly(runtimeAsyncContinuationLayout)])
                {
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasAsyncVariant(reader, "CaptureObjectAcrossAwait", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "CaptureMultipleRefsAcrossAwait", out diag), diag);
            Assert.True(R2RAssert.HasContinuationLayout(reader, "CaptureObjectAcrossAwait", out diag), diag);
            Assert.True(R2RAssert.HasContinuationLayout(reader, "CaptureMultipleRefsAcrossAwait", out diag), diag);
            Assert.True(R2RAssert.HasResumptionStubFixup(reader, "CaptureObjectAcrossAwait", out diag), diag);
            Assert.True(R2RAssert.AsyncMethodsWithResumptionStubsAreAdjacent(reader, out diag), diag);
        }
    }

    /// <summary>
    /// PR #125420: [ASYNC] variant generation for devirtualizable async call patterns
    /// (sealed class and interface dispatch through AsyncAwareVirtualMethodResolutionAlgorithm).
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void RuntimeAsyncDevirtualize()
    {
        var runtimeAsyncDevirtualize = new CompiledAssembly
        {
            AssemblyName = nameof(RuntimeAsyncDevirtualize),
            SourceResourceNames =
            [
                "RuntimeAsync/AsyncDevirtualize.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(RuntimeAsyncDevirtualize),
            [
                new(nameof(RuntimeAsyncDevirtualize), [new CrossgenAssembly(runtimeAsyncDevirtualize)])
                {
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasAsyncVariant(reader, "OpenImpl.GetValueAsync(", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "SealedImpl.GetValueAsync(", out diag), diag);
        }
    }

    /// <summary>
    /// PR #124203: Async methods without yield points may omit resumption stubs.
    /// Validates that no-yield async methods still produce [ASYNC] variants.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void RuntimeAsyncNoYield()
    {
        var runtimeAsyncNoYield = new CompiledAssembly
        {
            AssemblyName = nameof(RuntimeAsyncNoYield),
            SourceResourceNames =
            [
                "RuntimeAsync/AsyncNoYield.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(RuntimeAsyncNoYield),
            [
                new(nameof(RuntimeAsyncNoYield), [new CrossgenAssembly(runtimeAsyncNoYield)])
                {
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasAsyncVariant(reader, "AsyncButNoAwait", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "AsyncWithConditionalAwait", out diag), diag);
        }
    }

    /// <summary>
    /// Validates that ResumptionStubEntryPoint fixups are deduplicated for a method:
    /// even with multiple suspension points and forced compilation retries (via
    /// --determinism-stress), each compiled method should have exactly one
    /// ResumptionStubEntryPoint fixup.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void RuntimeAsyncResumptionStubFixupDedup()
    {
        var asm = new CompiledAssembly
        {
            AssemblyName = nameof(RuntimeAsyncResumptionStubFixupDedup),
            SourceResourceNames =
            [
                "RuntimeAsync/AsyncMultipleSuspensionPoints.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(RuntimeAsyncResumptionStubFixupDedup),
            [
                new(nameof(RuntimeAsyncResumptionStubFixupDedup), [new CrossgenAssembly(asm)])
                {
                    // Force each method to be compiled multiple times so that
                    // any non-deduplicated fixup additions become observable.
                    AdditionalArgs = { "--determinism-stress=2" },
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasAsyncVariant(reader, ".MultipleAwaits(", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, ".MultipleAwaitsWithRefs(", out diag), diag);
            Assert.True(R2RAssert.HasResumptionStubFixup(reader, ".MultipleAwaits(", out diag), diag);
            Assert.True(R2RAssert.HasResumptionStubFixup(reader, ".MultipleAwaitsWithRefs(", out diag), diag);
            Assert.True(R2RAssert.HasFixupKindCountOnMethod(reader, ReadyToRunFixupKind.ResumptionStubEntryPoint, ".MultipleAwaits(", 1, out diag), diag);
            Assert.True(R2RAssert.HasFixupKindCountOnMethod(reader, ReadyToRunFixupKind.ResumptionStubEntryPoint, ".MultipleAwaitsWithRefs(", 1, out diag), diag);
            Assert.True(R2RAssert.AsyncMethodsWithResumptionStubsAreAdjacent(reader, out diag), diag);
        }
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    public void RuntimeAsyncWasmDiagnosticIPFixups()
    {
        var asm = new CompiledAssembly
        {
            AssemblyName = nameof(RuntimeAsyncWasmDiagnosticIPFixups),
            SourceResourceNames =
            [
                "RuntimeAsync/AsyncMultipleSuspensionPoints.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(RuntimeAsyncWasmDiagnosticIPFixups),
            [
                new(nameof(RuntimeAsyncWasmDiagnosticIPFixups), [new CrossgenAssembly(asm)])
                {
                    AdditionalArgs = { "--determinism-stress=2" },
                    OutputFileExtension = ".wasm",
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            Assert.True(
                WasmR2RAssert.HasExpectedAsyncResumeInfoFixups(reader, out string diagnostic),
                diagnostic);
            Assert.True(
                R2RAssert.WasmAsyncResumeTargetsMatchRuntimeFunctionOrder(reader, out diagnostic),
                diagnostic);
        }
    }

    /// <summary>
    /// PR #121679: MutableModule async references + cross-module inlining
    /// of runtime-async methods with cross-module dependency.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void RuntimeAsyncCrossModule()
    {
        var asyncDepLib = new CompiledAssembly
        {
            AssemblyName = "AsyncDepLib",
            SourceResourceNames =
            [
                "RuntimeAsync/Dependencies/AsyncDepLib.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
        };
        var runtimeAsyncCrossModule = new CompiledAssembly
        {
            AssemblyName = nameof(RuntimeAsyncCrossModule),
            SourceResourceNames =
            [
                "RuntimeAsync/AsyncCrossModule.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
            References = [asyncDepLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(RuntimeAsyncCrossModule),
            [
                new(nameof(RuntimeAsyncCrossModule),
                [
                    new CrossgenAssembly(runtimeAsyncCrossModule),
                    new CrossgenAssembly(asyncDepLib)
                    {
                        Kind = Crossgen2InputKind.Reference,
                        Options = [Crossgen2AssemblyOption.CrossModuleOptimization],
                    },
                ])
                {
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasManifestRef(reader, "AsyncDepLib", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "CallCrossModuleAsync", out diag), diag);
        }
    }

    // =====================================================================
    // Tier 1: Critical intersection tests
    // =====================================================================

    /// <summary>
    /// Composite mode with sync cross-module inlining.
    /// Validates that inlining info (CrossModuleInlineInfo or InliningInfo2) is
    /// properly populated (CompositeBasic only validates ManifestRef).
    /// </summary>
    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    [InlineData(false)]
    [InlineData(true)]
    public void CompositeCrossModuleInlining(bool stripInliningInfo)
    {
        var inlineableLib = new CompiledAssembly
        {
            AssemblyName = "InlineableLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/InlineableLib.cs"],
        };
        var compositeMain = new CompiledAssembly
        {
            AssemblyName = "CompositeCrossModuleInlining",
            SourceResourceNames = ["CrossModuleInlining/BasicInlining.cs"],
            References = [inlineableLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(CompositeCrossModuleInlining),
            [
                new(nameof(CompositeCrossModuleInlining),
                [
                    new CrossgenAssembly(inlineableLib),
                    new CrossgenAssembly(compositeMain),
                ])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    AdditionalArgs = stripInliningInfo ? ["--strip-inlining-info"] : [],
                    Validate = Validate,
                },
            ]));

        void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasManifestRef(reader, "InlineableLib", out diag), diag);
            Assert.NotEmpty(reader.ReadyToRunAssemblyHeaders);
            Assert.All(reader.ReadyToRunAssemblyHeaders, header =>
                Assert.Equal(!stripInliningInfo, header.Sections.ContainsKey(ReadyToRunSectionType.InliningInfo2)));
            if (!stripInliningInfo)
            {
                Assert.True(R2RAssert.HasInlinedMethod(reader, "TestGetValue", "GetValue", out diag), diag);
            }
        }
    }

    /// <summary>
    /// Negative test: a composite image whose only inputs are the inlinee and the inliner
    /// assemblies does NOT produce a CrossModuleInlineInfo section. CrossModuleInlineInfo only records
    /// inlining where the inlinee module is outside the compiled image's version bubble
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void CompositeDoesNotProduceCrossModuleInliningInfo()
    {
        var inlineableLib = new CompiledAssembly
        {
            AssemblyName = "InlineableLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/InlineableLib.cs"],
        };
        var compositeMain = new CompiledAssembly
        {
            AssemblyName = nameof(CompositeDoesNotProduceCrossModuleInliningInfo),
            SourceResourceNames = ["CrossModuleInlining/BasicInlining.cs"],
            References = [inlineableLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(CompositeDoesNotProduceCrossModuleInliningInfo),
            [
                new(nameof(CompositeDoesNotProduceCrossModuleInliningInfo),
                [
                    new CrossgenAssembly(inlineableLib),
                    new CrossgenAssembly(compositeMain),
                ])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            // Inlining still happens in composite mode — recorded in InliningInfo2 — confirming
            // the assertion below is meaningful (we are not just looking at a no-op compilation).
            Assert.True(R2RAssert.HasInlinedMethod(reader, "TestGetValue", "GetValue", out diag), diag);

            // But no CrossModuleInlineInfo section/entries should be present in composite output.
            Assert.False(R2RAssert.HasCrossModuleInliningInfo(reader, out diag), diag);
        }
    }

    /// <summary>
    /// Positive complement to <see cref="CompositeDoesNotProduceCrossModuleInliningInfo"/>:
    /// composite mode produces a CrossModuleInlineInfo section when an inlineable method
    /// comes from an assembly outside the version bubble (passed as a Reference with
    /// --opt-cross-module).
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void CompositeProducesCrossModuleInliningInfoForExternalReference()
    {
        var inlineableLib = new CompiledAssembly
        {
            AssemblyName = "InlineableLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/InlineableLib.cs"],
        };
        var compositeLib = new CompiledAssembly
        {
            AssemblyName = "CompositeLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/CompositeLib.cs"],
        };
        var compositeMain = new CompiledAssembly
        {
            AssemblyName = nameof(CompositeProducesCrossModuleInliningInfoForExternalReference),
            SourceResourceNames = ["CrossModuleInlining/BasicInlining.cs"],
            References = [inlineableLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(CompositeProducesCrossModuleInliningInfoForExternalReference),
            [
                new(nameof(CompositeProducesCrossModuleInliningInfoForExternalReference),
                [
                    new CrossgenAssembly(inlineableLib)
                    {
                        Kind = Crossgen2InputKind.Reference,
                        Options = [Crossgen2AssemblyOption.CrossModuleOptimization],
                    },
                    new CrossgenAssembly(compositeLib),
                    new CrossgenAssembly(compositeMain),
                ])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasManifestRef(reader, "InlineableLib", out diag), diag);
            Assert.True(R2RAssert.HasCrossModuleInlinedMethod(reader, "TestGetValue", "GetValue", out diag), diag);
            Assert.True(R2RAssert.HasCrossModuleInliningInfo(reader, out diag), diag);
        }
    }

    /// <summary>
    /// Composite mode with runtime-async methods in both assemblies.
    /// Validates async variants exist in composite output.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void CompositeAsync()
    {
        var asyncCompositeLib = new CompiledAssembly
        {
            AssemblyName = "AsyncCompositeLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/AsyncCompositeLib.cs"],
            Features = { RuntimeAsyncFeature },
        };
        var compositeAsyncMain = new CompiledAssembly
        {
            AssemblyName = "CompositeAsyncMain",
            SourceResourceNames = ["CrossModuleInlining/CompositeAsync.cs"],
            Features = { RuntimeAsyncFeature },
            References = [asyncCompositeLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(CompositeAsync),
            [
                new(nameof(CompositeAsync),
                [
                    new CrossgenAssembly(asyncCompositeLib),
                    new CrossgenAssembly(compositeAsyncMain),
                ])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasManifestRef(reader, "AsyncCompositeLib", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "CallCompositeAsync", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "GetValueAsync", out diag), diag);
        }
    }

    /// <summary>
    /// Composite + runtime-async + intra-bubble inlining matrix test.
    /// Verifies that, in composite mode, awaitless async candidates ARE inlined into
    /// their callers.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void CompositeAsyncInliningMatrix()
    {
        var asyncInlineCandidatesLib = new CompiledAssembly
        {
            AssemblyName = "AsyncInlineCandidatesLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/AsyncInlineCandidatesLib.cs"],
            Features = { RuntimeAsyncFeature },
        };
        var asyncInlineCallers = new CompiledAssembly
        {
            AssemblyName = "AsyncInlineCallers",
            SourceResourceNames = ["CrossModuleInlining/AsyncInlineCallers.cs"],
            Features = { RuntimeAsyncFeature },
            References = [asyncInlineCandidatesLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(CompositeAsyncInliningMatrix),
            [
                new(nameof(CompositeAsyncInliningMatrix),
                [
                    new CrossgenAssembly(asyncInlineCandidatesLib),
                    new CrossgenAssembly(asyncInlineCallers),
                ])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasManifestRef(reader, "AsyncInlineCandidatesLib", out diag), diag);

            // Awaitless async candidates: should be inlined into their callers.
            Assert.True(R2RAssert.HasInlinedMethod(reader, "CallReturnTaskNoAwait", "ReturnTaskNoAwait", out diag), diag);
            Assert.True(R2RAssert.HasInlinedMethod(reader, "CallReturnTaskPrimitiveNoAwait", "ReturnTaskPrimitiveNoAwait", out diag), diag);
            Assert.True(R2RAssert.HasInlinedMethod(reader, "CallReturnTaskClassNoAwait", "ReturnTaskClassNoAwait", out diag), diag);
        }
    }

    /// <summary>
    /// Validate that async thunks with generic owning types are correctly emitted in composite mode.
    /// Async thunks (and all "faux" method IL stubs) strip the instantiation away when constructing a MethodWithToken.
    /// This is fine for the Method instantiation, but the Type instantiation needs to be tracked properly.
    /// https://github.com/dotnet/runtime/pull/126904 added support for ensuring the OwningType signature modifier is emitted
    /// for these methods.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void CompositeAsyncGenericTypes()
    {
        var asyncGenericTypeLib = new CompiledAssembly
        {
            AssemblyName = "AsyncGenericTypeLib",
            SourceResourceNames =
            [
                "RuntimeAsync/Dependencies/AsyncGenericTypeLib.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
        };
        var compositeAsyncGenericTypesMain = new CompiledAssembly
        {
            AssemblyName = "CompositeAsyncGenericTypesMain",
            SourceResourceNames =
            [
                "RuntimeAsync/CompositeAsyncGenericTypesMain.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
            References = [asyncGenericTypeLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(CompositeAsyncGenericTypes),
            [
                new(nameof(CompositeAsyncGenericTypes),
                [
                    new CrossgenAssembly(asyncGenericTypeLib),
                    new CrossgenAssembly(compositeAsyncGenericTypesMain),
                ])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            // Async thunks for the consumer's instantiated callers.
            Assert.True(R2RAssert.HasAsyncVariant(reader, "CallGenericContainerInt", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "CallGenericContainerString", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "CallGenericMethodOnGenericTypeIntLong", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "CallGenericMethodOnGenericTypeStringObject", out diag), diag);

            // Async thunks for the library's generic-type methods, asserted with their
            // generic-arg instantiations to ensure we aren't matching only the open
            // (unspecialized) method signature. Reference-type instantiations are shared
            // through the canonical (__Canon) form, so the string consumer's calls also
            // produce the __Canon variant rather than a separate <String> entry.
            Assert.True(R2RAssert.HasAsyncVariant(reader, "GenericContainer`1<int>.GetValueAsync", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "GenericContainer`1<__Canon>.GetValueAsync", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "GenericContainer`1<int>.CombineAsync<long>", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "GenericContainer`1<__Canon>.CombineAsync<__Canon>", out diag), diag);
        }
    }

    /// <summary>
    /// Non-composite runtime-async + cross-module inlining where the inlinee
    /// captures GC refs across await points. Validates that ContinuationLayout
    /// fixups correctly reference cross-module types via MutableModule tokens.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void AsyncCrossModuleContinuation()
    {
        var asyncDepLibCont = new CompiledAssembly
        {
            AssemblyName = "AsyncDepLibContinuation",
            SourceResourceNames =
            [
                "RuntimeAsync/Dependencies/AsyncDepLibContinuation.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
        };
        var asyncCrossModuleCont = new CompiledAssembly
        {
            AssemblyName = nameof(AsyncCrossModuleContinuation),
            SourceResourceNames =
            [
                "RuntimeAsync/AsyncCrossModuleContinuation.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
            References = [asyncDepLibCont]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(AsyncCrossModuleContinuation),
            [
                new(nameof(AsyncCrossModuleContinuation),
                [
                    new CrossgenAssembly(asyncCrossModuleCont),
                    new CrossgenAssembly(asyncDepLibCont)
                    {
                        Kind = Crossgen2InputKind.Reference,
                        Options = [Crossgen2AssemblyOption.CrossModuleOptimization],
                    },
                ])
                {
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasManifestRef(reader, "AsyncDepLibContinuation", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "CallCrossModuleCaptureRef", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "CallCrossModuleCaptureArray", out diag), diag);
        }
    }

    /// <summary>
    /// Two-step compilation: composite A+B, then non-composite C referencing A.
    /// Exercises the multi-compilation model.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void MultiStepCompositeAndNonComposite()
    {
        var libA = new CompiledAssembly
        {
            AssemblyName = "MultiStepLibA",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/MultiStepLibA.cs"],
        };
        var libB = new CompiledAssembly
        {
            AssemblyName = "MultiStepLibB",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/MultiStepLibB.cs"],
            References = [libA]
        };
        var consumer = new CompiledAssembly
        {
            AssemblyName = "MultiStepConsumer",
            SourceResourceNames = ["CrossModuleInlining/MultiStepConsumer.cs"],
            References = [libA]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(MultiStepCompositeAndNonComposite),
            [
                new("CompositeStep",
                [
                    new CrossgenAssembly(libA),
                    new CrossgenAssembly(libB),
                ])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    Validate = reader =>
                    {
                        string diag;
                        Assert.True(R2RAssert.HasManifestRef(reader, "MultiStepLibA", out diag), diag);
                    },
                },
                new("NonCompositeStep",
                [
                    new CrossgenAssembly(consumer),
                    new CrossgenAssembly(libA)
                    {
                        Kind = Crossgen2InputKind.Reference,
                        Options = [Crossgen2AssemblyOption.CrossModuleOptimization],
                    },
                ])
                {
                    Validate = reader =>
                    {
                        string diag;
                        Assert.True(R2RAssert.HasManifestRef(reader, "MultiStepLibA", out diag), diag);
                        Assert.True(R2RAssert.HasCrossModuleInlinedMethod(reader, "GetValueFromLibA", "GetValue", out diag), diag);
                    },
                },
            ]));
    }

    // =====================================================================
    // Tier 2: Depth coverage
    // =====================================================================

    /// <summary>
    /// Composite + runtime-async + cross-module devirtualization.
    /// Interface defined in AsyncInterfaceLib, call sites in CompositeAsyncDevirtMain.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void CompositeAsyncDevirtualize()
    {
        var asyncInterfaceLib = new CompiledAssembly
        {
            AssemblyName = "AsyncInterfaceLib",
            SourceResourceNames = ["RuntimeAsync/Dependencies/AsyncInterfaceLib.cs"],
            Features = { RuntimeAsyncFeature },
        };
        var compositeDevirtMain = new CompiledAssembly
        {
            AssemblyName = "CompositeAsyncDevirtMain",
            SourceResourceNames =
            [
                "RuntimeAsync/CompositeAsyncDevirtMain.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
            References = [asyncInterfaceLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(CompositeAsyncDevirtualize),
            [
                new(nameof(CompositeAsyncDevirtualize),
                [
                    new CrossgenAssembly(asyncInterfaceLib),
                    new CrossgenAssembly(compositeDevirtMain),
                ])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasManifestRef(reader, "AsyncInterfaceLib", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "CallOnSealed", out diag), diag);
        }
    }

    /// <summary>
    /// Composite + runtime-async caller awaiting a NON-runtime-async virtual callee that the JIT
    /// devirtualizes to a sealed receiver. Resolving the callee's async-variant thunk must unwrap it
    /// to the underlying EcmaMethod.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void CompositeAsyncDevirtNonAsyncCallee()
    {
        // Compiled WITHOUT runtime-async so the awaited virtuals get synthesized async-variant thunks.
        var nonAsyncCalleeLib = new CompiledAssembly
        {
            AssemblyName = "AsyncDevirtNonAsyncCalleeLib",
            SourceResourceNames = ["RuntimeAsync/Dependencies/AsyncDevirtNonAsyncCalleeLib.cs"],
        };
        var main = new CompiledAssembly
        {
            AssemblyName = "CompositeAsyncDevirtNonAsyncCalleeMain",
            SourceResourceNames = ["RuntimeAsync/CompositeAsyncDevirtNonAsyncCalleeMain.cs"],
            Features = { RuntimeAsyncFeature },
            References = [nonAsyncCalleeLib],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(CompositeAsyncDevirtNonAsyncCallee),
            [
                new(nameof(CompositeAsyncDevirtNonAsyncCallee),
                [
                    new CrossgenAssembly(nonAsyncCalleeLib),
                    new CrossgenAssembly(main),
                ])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasManifestRef(reader, "AsyncDevirtNonAsyncCalleeLib", out diag), diag);

            Assert.True(R2RAssert.HasAsyncVariant(reader, "WriterBase.CompleteValueTaskAsync(", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "WriterBase.CompleteTaskAsync(", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "AwaitInheritedValueTask(", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "AwaitInheritedTask(", out diag), diag);
        }
    }

    /// <summary>
    /// Composite with 3 assemblies in A→B→C transitive chain.
    /// Validates manifest refs for all three and transitive inlining.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void CompositeTransitive()
    {
        var externalLib = new CompiledAssembly
        {
            AssemblyName = "ExternalLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/ExternalLib.cs"],
        };
        var inlineableLibTransitive = new CompiledAssembly
        {
            AssemblyName = "InlineableLibTransitive",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/InlineableLibTransitive.cs"],
            References = [externalLib]
        };
        var compositeTransitiveMain = new CompiledAssembly
        {
            AssemblyName = "CompositeTransitive",
            SourceResourceNames = ["CrossModuleInlining/TransitiveReferences.cs"],
            References = [inlineableLibTransitive, externalLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(CompositeTransitive),
            [
                new(nameof(CompositeTransitive),
                [
                    new CrossgenAssembly(externalLib),
                    new CrossgenAssembly(inlineableLibTransitive),
                    new CrossgenAssembly(compositeTransitiveMain),
                ])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasManifestRef(reader, "InlineableLibTransitive", out diag), diag);
            Assert.True(R2RAssert.HasManifestRef(reader, "ExternalLib", out diag), diag);
        }
    }

    /// <summary>
    /// Non-composite runtime-async + transitive cross-module inlining.
    /// Chain: AsyncTransitiveMain → AsyncTransitiveLib → AsyncExternalLib.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void AsyncCrossModuleTransitive()
    {
        var asyncExternalLib = new CompiledAssembly
        {
            AssemblyName = "AsyncExternalLib",
            SourceResourceNames = ["RuntimeAsync/Dependencies/AsyncExternalLib.cs"],
        };
        var asyncTransitiveLib = new CompiledAssembly
        {
            AssemblyName = "AsyncTransitiveLib",
            SourceResourceNames =
            [
                "RuntimeAsync/Dependencies/AsyncTransitiveLib.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
            References = [asyncExternalLib]
        };
        var asyncTransitiveMain = new CompiledAssembly
        {
            AssemblyName = nameof(AsyncCrossModuleTransitive),
            SourceResourceNames =
            [
                "RuntimeAsync/AsyncTransitiveMain.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
            References = [asyncTransitiveLib, asyncExternalLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(AsyncCrossModuleTransitive),
            [
                new(nameof(AsyncCrossModuleTransitive),
                [
                    new CrossgenAssembly(asyncTransitiveMain),
                    new CrossgenAssembly(asyncExternalLib) { Kind = Crossgen2InputKind.Reference },
                    new CrossgenAssembly(asyncTransitiveLib)
                    {
                        Kind = Crossgen2InputKind.Reference,
                        Options = [Crossgen2AssemblyOption.CrossModuleOptimization],
                    },
                ])
                {
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasManifestRef(reader, "AsyncTransitiveLib", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "CallTransitiveValueAsync", out diag), diag);
        }
    }

    /// <summary>
    /// Composite + runtime-async + transitive (3 assemblies).
    /// Full combination of composite, async, and transitive references.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void CompositeAsyncTransitive()
    {
        var asyncExternalLib = new CompiledAssembly
        {
            AssemblyName = "AsyncExternalLib",
            SourceResourceNames = ["RuntimeAsync/Dependencies/AsyncExternalLib.cs"],
        };
        var asyncTransitiveLib = new CompiledAssembly
        {
            AssemblyName = "AsyncTransitiveLib",
            SourceResourceNames =
            [
                "RuntimeAsync/Dependencies/AsyncTransitiveLib.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
            References = [asyncExternalLib]
        };
        var compositeAsyncTransitiveMain = new CompiledAssembly
        {
            AssemblyName = "CompositeAsyncTransitive",
            SourceResourceNames =
            [
                "RuntimeAsync/AsyncTransitiveMain.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
            References = [asyncTransitiveLib, asyncExternalLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(CompositeAsyncTransitive),
            [
                new(nameof(CompositeAsyncTransitive),
                [
                    new CrossgenAssembly(asyncExternalLib),
                    new CrossgenAssembly(asyncTransitiveLib),
                    new CrossgenAssembly(compositeAsyncTransitiveMain),
                ])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasManifestRef(reader, "AsyncTransitiveLib", out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "CallTransitiveValueAsync", out diag), diag);
        }
    }

    /// <summary>
    /// Multi-step compilation with runtime-async in all assemblies.
    /// Step 1: Composite of async libs. Step 2: Non-composite consumer
    /// with cross-module inlining of async methods.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void MultiStepCompositeAndNonCompositeAsync()
    {
        var asyncDepLib = new CompiledAssembly
        {
            AssemblyName = "AsyncDepLibContinuation",
            SourceResourceNames = ["RuntimeAsync/Dependencies/AsyncDepLibContinuation.cs"],
            Features = { RuntimeAsyncFeature },
        };
        var asyncCompositeLib = new CompiledAssembly
        {
            AssemblyName = "AsyncCompositeLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/AsyncCompositeLib.cs"],
            Features = { RuntimeAsyncFeature },
        };
        var asyncConsumer = new CompiledAssembly
        {
            AssemblyName = "MultiStepAsyncConsumer",
            SourceResourceNames =
            [
                "RuntimeAsync/AsyncCrossModuleContinuation.cs",
                "RuntimeAsync/RuntimeAsyncMethodGenerationAttribute.cs",
            ],
            Features = { RuntimeAsyncFeature },
            References = [asyncDepLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(MultiStepCompositeAndNonCompositeAsync),
            [
                new("CompositeAsyncStep",
                [
                    new CrossgenAssembly(asyncDepLib),
                    new CrossgenAssembly(asyncCompositeLib),
                ])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    Validate = reader =>
                    {
                        string diag;
                        Assert.True(R2RAssert.HasManifestRef(reader, "AsyncDepLibContinuation", out diag), diag);
                        Assert.True(R2RAssert.HasAsyncVariant(reader, "CaptureRefAcrossAwait", out diag), diag);
                    },
                },
                new("NonCompositeAsyncStep",
                [
                    new CrossgenAssembly(asyncConsumer),
                    new CrossgenAssembly(asyncDepLib)
                    {
                        Kind = Crossgen2InputKind.Reference,
                        Options = [Crossgen2AssemblyOption.CrossModuleOptimization],
                    },
                ])
                {
                    Validate = reader =>
                    {
                        string diag;
                        Assert.True(R2RAssert.HasManifestRef(reader, "AsyncDepLibContinuation", out diag), diag);
                        Assert.True(R2RAssert.HasAsyncVariant(reader, "CallCrossModuleCaptureRef", out diag), diag);
                    },
                },
            ]));
    }

    /// <summary>
    /// Tests cross-module generic compilation where multiple generic instantiations
    /// from an --opt-cross-module library each inline the same utility method.
    /// This produces multiple cross-module inliners for the same inlinee in the
    /// CrossModuleInlineInfo section, exercising the absolute-index encoding
    /// (not delta-encoded) for cross-module inliner entries.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void CrossModuleGenericMultiInliner()
    {
        var crossModuleGenericLib = new CompiledAssembly
        {
            AssemblyName = "CrossModuleGenericLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/CrossModuleGenericLib.cs"],
        };
        var consumer = new CompiledAssembly
        {
            AssemblyName = "MultiInlinerConsumer",
            SourceResourceNames = ["CrossModuleInlining/MultiInlinerConsumer.cs"],
            References = [crossModuleGenericLib]
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(CrossModuleGenericMultiInliner),
            [
                new(consumer.AssemblyName,
                [
                    new CrossgenAssembly(crossModuleGenericLib)
                    {
                        Kind = Crossgen2InputKind.Reference,
                        Options = [Crossgen2AssemblyOption.CrossModuleOptimization],
                    },
                    new CrossgenAssembly(consumer),
                ])
                {
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasManifestRef(reader, "CrossModuleGenericLib", out diag), diag);
            Assert.True(R2RAssert.HasCrossModuleInliningInfo(reader, out diag), diag);

            // Verify that GetValue has cross-module inliners from both GenericWrapperA and GenericWrapperB.
            // This exercises the cross-module inliner parsing path where indices
            // must be read as absolute values, not delta-accumulated, and validates
            // that the resolved method names match the expected inliners.
            Assert.True(R2RAssert.HasCrossModuleInliners(reader, "GetValue", ["GenericWrapperA", "GenericWrapperB"], out diag), diag);
        }
    }

    /// <summary>
    /// Tests cross-module generic compilation where the runtime-async variant of a method from an
    /// --opt-cross-module library is compiled into the consumer and inlines another library method.
    /// The inlining info must reference the IL body fixup that was recorded for the async variant.
    /// </summary>
    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void AsyncCrossModuleGenericInliner()
    {
        var asyncCrossModuleGenericLib = new CompiledAssembly
        {
            AssemblyName = "AsyncCrossModuleGenericLib",
            SourceResourceNames = ["CrossModuleInlining/Dependencies/AsyncCrossModuleGenericLib.cs"],
            Features = { RuntimeAsyncFeature },
        };
        var consumer = new CompiledAssembly
        {
            AssemblyName = "AsyncGenericInlinerConsumer",
            SourceResourceNames = ["CrossModuleInlining/AsyncGenericInlinerConsumer.cs"],
            References = [asyncCrossModuleGenericLib],
            Features = { RuntimeAsyncFeature },
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(AsyncCrossModuleGenericInliner),
            [
                new(consumer.AssemblyName,
                [
                    new CrossgenAssembly(asyncCrossModuleGenericLib)
                    {
                        Kind = Crossgen2InputKind.Reference,
                        Options = [Crossgen2AssemblyOption.CrossModuleOptimization],
                    },
                    new CrossgenAssembly(consumer),
                ])
                {
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;
            Assert.True(R2RAssert.HasManifestRef(reader, "AsyncCrossModuleGenericLib", out diag), diag);
            Assert.True(R2RAssert.HasCrossModuleInliningInfo(reader, out diag), diag);
            Assert.True(R2RAssert.HasCrossModuleInliners(reader, "GetAsyncGenericValue", ["InvokeGetValueAsync"], out diag), diag);
            Assert.True(R2RAssert.HasAsyncVariant(reader, "GetValueTask", out diag), diag);
            Assert.True(R2RAssert.HasCrossModuleInlinerCount(reader, "GetSharedInlineeValue", "GetValueTask", 1, out diag), diag);
        }
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void VirtualMethodGenericsNonGVM()
    {
        var nonGvmLib = new CompiledAssembly
        {
            AssemblyName = nameof(VirtualMethodGenericsNonGVM),
            SourceResourceNames = ["VirtualMethodGenerics/NonGVM.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(VirtualMethodGenericsNonGVM),
            [
                new(nameof(VirtualMethodGenericsNonGVM), [new CrossgenAssembly(nonGvmLib)])
                {
                    Options = [Crossgen2Option.GenerateUnboxingStubs],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            AssertNonGVMImplementationsCompiled(reader);

            string diag;

            // Test8: non-generic value type - both interface and Object.ToString dispatch arrive
            // with a boxed 'this' and so need an unboxing thunk
            Assert.True(R2RAssert.HasUnboxingThunk(reader, "Test8", "Test8Method", out diag), diag);
            Assert.True(R2RAssert.HasUnboxingThunk(reader, "Test8", "ToString", out diag), diag);

            // Test9: generic value type, exact instantiation
            Assert.True(R2RAssert.HasUnboxingThunk(reader, "Test9`1<int>", "Test9Method", out diag), diag);
            Assert.True(R2RAssert.HasUnboxingThunk(reader, "Test9`1<int>", "ToString", out diag), diag);

            // Test9: shared instantiation - the thunk additionally recovers the generic context
            // from the boxed instance's MethodTable
            Assert.True(R2RAssert.HasUnboxingThunk(reader, "Test9`1<__Canon>", "Test9Method", out diag), diag);
            Assert.True(R2RAssert.HasUnboxingThunk(reader, "Test9`1<__Canon>", "ToString", out diag), diag);
        }
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    public void WasmVirtualMethodGenericsNonGVM()
    {
        var nonGvmLib = new CompiledAssembly
        {
            AssemblyName = nameof(WasmVirtualMethodGenericsNonGVM),
            SourceResourceNames = ["VirtualMethodGenerics/NonGVM.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(WasmVirtualMethodGenericsNonGVM),
            [
                new(nameof(WasmVirtualMethodGenericsNonGVM), [new CrossgenAssembly(nonGvmLib)])
                {
                    Options = [Crossgen2Option.GenerateUnboxingStubs],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            AssertNonGVMImplementationsCompiled(reader);

            Assert.True(R2RAssert.HasStringThunkWithPrefix(reader, "U", out string diag), diag);
            Assert.True(R2RAssert.HasStringThunkWithPrefix(reader, "UG", out diag), diag);
            Assert.True(R2RAssert.HasStringThunk(reader, "UGviiii", out diag), diag);
            Assert.True(R2RAssert.HasStringThunk(reader, "UGvriiii", out diag), diag);
            Assert.True(R2RAssert.HasStringThunk(reader, "MS56Tp", out diag), diag);
            Assert.True(R2RAssert.HasStringThunk(reader, "MS56Tip", out diag), diag);
            Assert.True(R2RAssert.HasStringThunk(reader, "MS16Tp", out diag), diag);
            Assert.True(R2RAssert.HasStringThunk(reader, "IS16Tip", out diag), diag);
            Assert.True(R2RAssert.HasStringThunk(reader, "IS56Tip", out diag), diag);
            Assert.True(
                WasmR2RAssert.StringThunksShareFunctionDefinitionButRetainTableSlots(
                    reader,
                    "MS56Tp",
                    "MS16Tp",
                    out diag),
                diag);
        }
    }

    [Fact]
    public void VirtualMethodGenericsArrayInterfaceMethods()
    {
        var arrayInterfaceLib = new CompiledAssembly
        {
            AssemblyName = nameof(VirtualMethodGenericsArrayInterfaceMethods),
            SourceResourceNames = ["VirtualMethodGenerics/ArrayInterfaceMethods.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(VirtualMethodGenericsArrayInterfaceMethods),
            [
                new(nameof(VirtualMethodGenericsArrayInterfaceMethods), [new CrossgenAssembly(arrayInterfaceLib)])
                {
                    Options = [Crossgen2Option.Composite, Crossgen2Option.Optimize],
                    AdditionalArgs = ["--unrooted-input-file-paths", TestPaths.SystemPrivateCoreLibPath],
                    OutputFileExtension = TestPaths.IsWasmTarget ? ".wasm" : ".dll",
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;

            Assert.True(R2RAssert.HasCompiledMethod(reader, "System.SZArrayHelper", "get_Count", out diag, ["EmptyArrayElement"]), diag);
            Assert.True(R2RAssert.HasCompiledMethod(reader, "System.SZArrayHelper", "get_Item", out diag, ["IndexedArrayElement"]), diag);
            Assert.True(R2RAssert.HasCompiledMethod(reader, "System.SZArrayHelper", "get_Count", out diag, ["__Canon"]), diag);
        }
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void VirtualMethodGenericsGVM()
    {
        var gvmLib = new CompiledAssembly
        {
            AssemblyName = nameof(VirtualMethodGenericsGVM),
            SourceResourceNames = ["VirtualMethodGenerics/GVM.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(VirtualMethodGenericsGVM),
            [
                new(nameof(VirtualMethodGenericsGVM), [new CrossgenAssembly(gvmLib)])
                {
                    Options = [Crossgen2Option.GenerateUnboxingStubs],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            AssertGVMImplementationsCompiled(reader);

            // Test8: Value-type interface GVM unboxing thunk
            ReadyToRunMethod unboxingThunk = Assert.Single(
                R2RAssert.GetAllMethods(reader),
                method => method.DeclaringType == "Test8" &&
                    method.Name == "Test8Method" &&
                    method.InstanceArgs is ["int"] &&
                    method.SignatureString.Contains("[UNBOX]", StringComparison.Ordinal));
            Assert.NotEmpty(unboxingThunk.RuntimeFunctions);
        }
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void VirtualFunctionOverrideFixupFormatting()
    {
        CompiledAssembly input = new()
        {
            AssemblyName = nameof(VirtualFunctionOverrideFixupFormatting),
            SourceResourceNames = ["VirtualFunctionOverrideSignatureFormatting/DefaultInterfaceMethod.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(VirtualFunctionOverrideFixupFormatting),
            [
                new(nameof(VirtualFunctionOverrideFixupFormatting), [new CrossgenAssembly(input)])
                {
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            ReadyToRunImportSection.ImportSectionEntry? checkFixup = reader.ImportSections
                .SelectMany(section => section.Entries)
                .FirstOrDefault(entry => entry.Signature.FixupKind == ReadyToRunFixupKind.Check_VirtualFunctionOverride);
            Assert.NotNull(checkFixup);

            Assert.EndsWith(
                " (CHECK_VIRTUAL_FUNCTION_OVERRIDE)",
                checkFixup.Signature.ToString(new SignatureFormattingOptions()),
                StringComparison.Ordinal);

            int signatureOffset = checkFixup.GetSignatureOffset(reader);
            byte originalFixupType = reader.Image[signatureOffset];
            reader.Image[signatureOffset] = (byte)(
                (originalFixupType & (byte)ReadyToRunFixupKind.ModuleOverride) |
                (byte)ReadyToRunFixupKind.Verify_VirtualFunctionOverride);
            try
            {
                Assert.EndsWith(
                    " (VERIFY_VIRTUAL_FUNCTION_OVERRIDE)",
                    checkFixup.Signature.ToString(new SignatureFormattingOptions()),
                    StringComparison.Ordinal);
            }
            finally
            {
                reader.Image[signatureOffset] = originalFixupType;
            }
        }
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    public void WasmVirtualMethodGenericsGVM()
    {
        var gvmLib = new CompiledAssembly
        {
            AssemblyName = nameof(WasmVirtualMethodGenericsGVM),
            SourceResourceNames = ["VirtualMethodGenerics/GVM.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(WasmVirtualMethodGenericsGVM),
            [
                new(nameof(WasmVirtualMethodGenericsGVM), [new CrossgenAssembly(gvmLib)])
                {
                    Options = [Crossgen2Option.GenerateUnboxingStubs],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            AssertGVMImplementationsCompiled(reader);

            Assert.True(R2RAssert.HasStringThunk(reader, "UMiiii", out string diag), diag);
        }
    }

    private static void AssertNonGVMImplementationsCompiled(ReadyToRunReader reader)
    {
        string diag;

        // Test1: Interface impl on generic base type
        Assert.True(R2RAssert.HasCompiledMethod(reader, "Test1A`1<int>", "Test1Method", out diag), diag);

        // Test2: Virtual override on generic intermediate type
        Assert.True(R2RAssert.HasCompiledMethod(reader, "Test2C`1<int>", "Test2Method", out diag), diag);

        // Test3: Explicit DIM
        Assert.True(R2RAssert.HasCompiledMethod(reader, "ITest3WithDim`1<int>", "ITest3Base.Test3Method", out diag), diag);

        // Test4: Explicit interface impl on generic base
        Assert.True(R2RAssert.HasCompiledMethod(reader, "Test4A`1<int>", "ITest4<T>.Test4Method", out diag), diag);

        // Test5: Interface dispatch resolves to override on intermediate type
        Assert.True(R2RAssert.HasCompiledMethod(reader, "Test5B`1<int>", "Test5Method", out diag), diag);

        // Test6: Interface reimplementation with new slot
        Assert.True(R2RAssert.HasCompiledMethod(reader, "Test6B`1<int>", "Test6Method", out diag), diag);

        // Test7: Non-final DIM
        Assert.True(R2RAssert.HasCompiledMethod(reader, "ITest7`1<int>", "Test7Method", out diag), diag);

        // Test12: Delegate over an interface method implemented on a generic base type
        Assert.True(R2RAssert.HasCompiledMethod(reader, "Test12A`1<int>", "Test12Method", out diag), diag);

        // Test13: Delegate over a virtual method overridden on a generic intermediate type
        Assert.True(R2RAssert.HasCompiledMethod(reader, "Test13B`1<int>", "Test13Method", out diag), diag);
    }

    private static void AssertGVMImplementationsCompiled(ReadyToRunReader reader)
    {
        string diag;

        // Test1: Interface GVM on base type
        Assert.True(R2RAssert.HasCompiledMethod(reader, "Test1A", "Test1Method", out diag, ["int"]), diag);

        // Test2: Interface GVM override on intermediate type
        Assert.True(R2RAssert.HasCompiledMethod(reader, "Test2B", "Test2Method", out diag, ["int"]), diag);

        // Test3: Explicit interface GVM impl on generic base
        Assert.True(R2RAssert.HasCompiledMethod(reader, "Test3A`1<int>", "ITest3<T>.Test3Method", out diag, ["int"]), diag);

        // Test4: Interface GVM reimplementation with new slot
        Assert.True(R2RAssert.HasCompiledMethod(reader, "Test4B", "Test4Method", out diag, ["int"]), diag);

        // Test5: Non-final default interface GVM
        Assert.True(R2RAssert.HasCompiledMethod(reader, "ITest5", "Test5Method", out diag, ["int"]), diag);

        // Test6: Explicit DIM with generic method
        Assert.True(R2RAssert.HasCompiledMethod(reader, "ITest6WithDim`1<int>", "ITest6Base.Test6Method", out diag, ["int"]), diag);

        // Test7: Static virtual generic method
        Assert.True(R2RAssert.HasCompiledMethod(reader, "ITest7`1<int>", "ITest7Base.Test7Method", out diag, ["int"]), diag);
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsNotWasmTarget))]
    public void VirtualMethodGenericsGenericLookup()
    {
        var genericLookupLib = new CompiledAssembly
        {
            AssemblyName = nameof(VirtualMethodGenericsGenericLookup),
            SourceResourceNames = ["VirtualMethodGenerics/GenericLookup.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(VirtualMethodGenericsGenericLookup),
            [
                new(nameof(VirtualMethodGenericsGenericLookup), [new CrossgenAssembly(genericLookupLib)])
                {
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            string diag;

            // The generic type instantiation is reached only through a GenericLookupSignature
            // fixup, so its virtual method must still be discovered and compiled.
            Assert.True(R2RAssert.HasCompiledMethod(reader, "TestA`2<__Canon,int>", "TestMethod", out diag), diag);
        }
    }

    [Fact]
    public void MissingVirtualSignature()
    {
        var missingDependency = new CompiledAssembly
        {
            AssemblyName = nameof(MissingVirtualSignature) + "Dependency",
            SourceResourceNames = ["MissingVirtualSignature/Dependency.cs"],
        };
        var input = new CompiledAssembly
        {
            AssemblyName = nameof(MissingVirtualSignature),
            SourceResourceNames = ["MissingVirtualSignature/Input.cs"],
            References = [missingDependency],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(MissingVirtualSignature),
            [
                new(nameof(MissingVirtualSignature), [new CrossgenAssembly(input)])
                {
                    AdditionalArgs = ["--parallelism", "1"],
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            Assert.True(R2RAssert.HasCompiledMethod(reader, "EntryPoints", "CompilableMethod", out string diag), diag);
            Assert.False(R2RAssert.HasCompiledMethod(reader, "IMissingSignature`1<__Canon>", "GetMissingType", out diag), diag);
        }
    }

    [Fact]
    public void ForeignGenericCycle()
    {
        var dependency = new CompiledAssembly
        {
            AssemblyName = nameof(ForeignGenericCycle) + "Dependency",
            SourceResourceNames = ["ForeignGenericCycle/Dependency.cs"],
        };
        var input = new CompiledAssembly
        {
            AssemblyName = nameof(ForeignGenericCycle),
            SourceResourceNames = ["ForeignGenericCycle/Input.cs"],
            References = [dependency],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(ForeignGenericCycle),
            [
                new(nameof(ForeignGenericCycle),
                    [new CrossgenAssembly(input), new CrossgenAssembly(dependency) { Kind = Crossgen2InputKind.Reference }])
                {
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            Assert.True(R2RAssert.HasCompiledMethod(reader, "EntryPoints", "Run", out string diag), diag);
            Assert.True(R2RAssert.HasCompiledMethod(reader, "Inner", "Register", out diag, ["__Canon"]), diag);
            Assert.True(R2RAssert.HasCompiledMethod(reader, "Decorator", "Register", out diag, ["__Canon"]), diag);
        }
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
    public void WebcilSegmentAlignment()
    {
        var input = new CompiledAssembly
        {
            AssemblyName = nameof(WebcilSegmentAlignment),
            SourceResourceNames = ["Webcil/WasmWebcilModule.cs"],
        };

        new R2RTestRunner(_output).Run(new R2RTestCase(
            nameof(WebcilSegmentAlignment),
            [
                new(nameof(WebcilSegmentAlignment), [new CrossgenAssembly(input)])
                {
                    Validate = Validate,
                },
            ]));

        static void Validate(ReadyToRunReader reader)
        {
            var webcilReader = Assert.IsType<WebcilImageReader>(reader.CompositeReader);
            WasmR2RAssert.AssertWebcilSegmentLayout(webcilReader, isComponentStub: false);
        }
    }
}
