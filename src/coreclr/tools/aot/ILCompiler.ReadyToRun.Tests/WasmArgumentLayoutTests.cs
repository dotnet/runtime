// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

extern alias crossgen2;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;

using crossgen2::ILCompiler;
using crossgen2::ILCompiler.DependencyAnalysis;
using crossgen2::ILCompiler.DependencyAnalysis.ReadyToRun;
using crossgen2::ILCompiler.DependencyAnalysis.Wasm;
using crossgen2::ILCompiler.ObjectWriter;
using crossgen2::ILCompiler.PortableCallHelpers;
using crossgen2::Internal.CallingConvention;
using crossgen2::Internal.JitInterface;
using CompilerPgo = crossgen2::Internal.Pgo;
using TypeSystemMetadataEmitter = crossgen2::Internal.TypeSystem.TypeSystemMetadataEmitter;

using ILCompiler.ReadyToRun.Tests.TestCasesRunner;
using ReadyToRunReader = ILCompiler.Reflection.ReadyToRun.ReadyToRunReader;
using WebcilImageReader = ILCompiler.Reflection.ReadyToRun.WebcilImageReader;

using Internal.ReadyToRunConstants;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;

using Xunit;
using Xunit.Abstractions;

namespace ILCompiler.ReadyToRun.Tests;

/// <summary>
/// Unit tests for the wasm argument layout crossgen2 computes. These drive the compiler's type
/// system directly, so they need neither a wasm JIT nor a runtime to execute against. They do
/// need a wasm System.Private.CoreLib, though: the type system context they build is always a
/// wasm one, but the corelib it reads comes from whatever the outer build targets, so on any
/// other target they would be computing wasm layouts from the wrong assembly.
/// </summary>
[ConditionalClass(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
public class WasmArgumentLayoutTests
{
    private const string CoreLibSimpleName = "System.Private.CoreLib";
    private const string Vector128OfT = "Vector128`1";
    private const string VectorOfT = "Vector`1";
    private const string Vector64OfT = "Vector64`1";
    private const string Vector256OfT = "Vector256`1";
    private const string Vector512OfT = "Vector512`1";
    private const string Int128Type = "Int128";
    private const string UInt128Type = "UInt128";
    private const string Decimal128Type = "Decimal128";

    private readonly ITestOutputHelper _output;

    public WasmArgumentLayoutTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InstrumentationSchemaTableDeduplicatesAndOrdersLayouts(bool reverse)
    {
        PgoInstrumentationSchema[] edges =
        [
            new() { InstrumentationKind = CompilerPgo.PgoInstrumentationKind.EdgeLongCount, Other = 12, Count = 1 },
            new() { InstrumentationKind = CompilerPgo.PgoInstrumentationKind.EdgeLongCount, ILOffset = 12, Count = 1 },
        ];
        PgoInstrumentationSchema[] alternateEdges =
        [
            new() { InstrumentationKind = CompilerPgo.PgoInstrumentationKind.EdgeLongCount, Other = 24, Count = 1 },
            new() { InstrumentationKind = CompilerPgo.PgoInstrumentationKind.EdgeLongCount, ILOffset = 12, Count = 1 },
        ];
        PgoInstrumentationSchemaTableNode.Layout(edges, sizeof(uint));
        PgoInstrumentationSchemaTableNode.Layout(alternateEdges, sizeof(uint));
        Assert.Equal(0, (int)edges[0].Offset);
        Assert.Equal(8, (int)edges[1].Offset);
        PgoInstrumentationSchemaTableNode table = new();
        if (reverse)
            table.Add(alternateEdges);
        var edgeEntry = table.Add(edges);
        table.Add(alternateEdges);
        Assert.Same(edgeEntry, table.Add(edges));

        PgoInstrumentationSchemaTableNode comparison = new();
        comparison.Add(alternateEdges);
        comparison.Add(edges);
        byte[] data = table.Encode();
        Assert.Equal(comparison.Encode(), data);
        Assert.Equal(2, BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4)));
        int blobOffset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(8 + table.GetIndex(edgeEntry) * 4));
        Assert.Equal(2, BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(blobOffset)));
        Assert.Equal(12, BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(blobOffset + 16)));
        Assert.Equal(12, BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(blobOffset + 24)));
        Assert.Equal(data.Length, BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(16)));

        Assert.Same(edgeEntry, table.Add(edges));
        PgoInstrumentationSchema[] lateEdges =
        [
            new() { InstrumentationKind = CompilerPgo.PgoInstrumentationKind.EdgeLongCount, Other = 36, Count = 1 },
        ];
        Assert.Throws<InvalidOperationException>(() => table.Add(lateEdges));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void InstrumentationSchemaLayoutRejectsInvalidCounterCounts(int count)
    {
        PgoInstrumentationSchema[] schema =
        [
            new() { InstrumentationKind = CompilerPgo.PgoInstrumentationKind.BasicBlockLongCount, Count = count },
        ];
        if (count == int.MaxValue)
            Assert.Throws<OverflowException>(() => PgoInstrumentationSchemaTableNode.Layout(schema, sizeof(uint)));
        else
            Assert.Throws<InvalidOperationException>(() => PgoInstrumentationSchemaTableNode.Layout(schema, sizeof(uint)));
    }

    public static IEnumerable<object[]> InstrumentationModes()
    {
        yield return [false];
        if (TestPaths.IsBrowserWasmTarget)
            yield return [true];
    }

    [Theory]
    [MemberData(nameof(InstrumentationModes))]
    public void RecursiveIntrinsicBodyHasOneEdgeProbe(bool instrument)
    {
        string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            string listingPath = Path.Combine(directory, "intrinsic.jit.txt");
            List<string> args =
            [
                TestPaths.SystemPrivateCoreLibPath,
                "--reference", Path.Combine(TestPaths.LibrariesDir, "*.dll"),
                "--targetos", TestPaths.TargetOS,
                "--targetarch", TestPaths.TargetArchitecture,
                "--obj-format", "wasm",
                "--optimize",
                "--parallelism", "1",
                "--singlemethodtypename", "System.Runtime.Intrinsics.Wasm.PackedSimd",
                "--singlemethodname", "PopCount",
                "--codegenopt:JitDisasm=*",
                $"--codegenopt:JitStdOutFile={listingPath}",
                "--out", Path.Combine(directory, "intrinsic.wasm"),
            ];
            if (instrument)
                args.Add("--pgo-instrumentation");
            R2RCompilationResult result = new R2RDriver(_output).Compile(args);
            Assert.True(result.Success, result.StandardOutput + result.StandardError);
            string listing = File.ReadAllText(listingPath);
            Assert.Equal(1, Regex.Matches(listing, @"\bi8x16\.popcnt\b").Count);
            Assert.Equal(instrument ? 1 : 0, Regex.Matches(listing, @"\bi64\.add\b").Count);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [MemberData(nameof(InstrumentationModes))]
    public void InlineeProfilingPreservesInlining(bool instrument)
    {
        string directory = Path.GetFullPath(Path.Combine("artifacts", "tmp", "inlinee-profiling", Path.GetRandomFileName()));
        Directory.CreateDirectory(directory);
        try
        {
            const string Source = """
                using System.Runtime.CompilerServices;
                public static class Callbacks
                {
                    [MethodImpl(MethodImplOptions.NoInlining)]
                    public static int Caller(int value) => Inlinee(value) + 1;
                    [MethodImpl(MethodImplOptions.AggressiveInlining)]
                    public static int Inlinee(int value) => value * 7;
                }
                """;
            string input = CompileCallbackAssembly(Source, Path.Combine(directory, "InlineProfile.dll"), optimize: true);
            string listingPath = Path.Combine(directory, "caller.jit.txt");
            List<string> args =
            [
                input,
                "--reference", Path.Combine(TestPaths.LibrariesDir, "*.dll"),
                "--targetos", TestPaths.TargetOS,
                "--targetarch", TestPaths.TargetArchitecture,
                "--obj-format", "wasm",
                "--optimize",
                "--parallelism", "1",
                "--singlemethodtypename", "Callbacks, InlineProfile",
                "--singlemethodname", "Caller",
                "--codegenopt:JitDisasm=Callbacks:Caller",
                $"--codegenopt:JitStdOutFile={listingPath}",
                "--out", Path.Combine(directory, "caller.wasm"),
            ];
            if (instrument)
                args.Add("--pgo-instrumentation");
            R2RCompilationResult result = new R2RDriver(_output).Compile(args);
            Assert.True(result.Success, result.StandardOutput + result.StandardError);
            string listing = File.ReadAllText(listingPath);
            Assert.Contains("; Assembly listing for method Callbacks:Caller", listing);
            Assert.DoesNotMatch(@"\b(?:deferred\.call|call_indirect|call)\b[^\r\n]*Callbacks:Inlinee", listing);
            Assert.Equal(instrument ? 2 : 0, Regex.Matches(listing, @"\bi64\.add\b").Count);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsBrowserWasmTarget))]
    [InlineData(true)]
    [InlineData(false)]
    public void PgoInstrumentationPreservesAllILWhenStrippingIsRequested(bool instrument)
    {
        string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            string input = CompileCallbackAssembly("""
                public static class Callbacks
                {
                    public static int Increment(int value) => value + 1;
                    public static int Decrement(int value) => value - 1;
                }
                """, Path.Combine(directory, "PgoIL.dll"), optimize: true);
            string listing = Path.Combine(directory, "pgo.jit.txt");
            List<string> args =
            [
                input, "--reference", Path.Combine(TestPaths.LibrariesDir, "*.dll"),
                "--targetos", "browser", "--targetarch", "wasm", "--strip-il-bodies", "--composite",
                "--optimize", "--parallelism", "1",
                "--codegenopt:JitDisasm=Callbacks:*", $"--codegenopt:JitStdOutFile={listing}",
                "--out", Path.Combine(directory, "PgoIL.r2r.wasm"),
            ];
            if (instrument)
                args.Add("--pgo-instrumentation");

            R2RCompilationResult result = new R2RDriver(_output).Compile(args);
            Assert.True(result.Success, result.StandardOutput + result.StandardError);
            Assert.Equal(instrument ? 2 : 0, Regex.Matches(File.ReadAllText(listing), @"\bi64\.add\b").Count);

            using var original = new PEReader(File.OpenRead(input));
            MetadataReader originalMetadata = original.GetMetadataReader();
            WebcilImageReader component = new(File.ReadAllBytes(Path.Combine(directory, "PgoIL.wasm")));
            var emitted = component.GetStandaloneAssemblyMetadata();
            foreach (MethodDefinitionHandle handle in originalMetadata.MethodDefinitions)
            {
                MethodDefinition definition = originalMetadata.GetMethodDefinition(handle);
                byte[] expected = instrument
                    ? original.GetMethodBody(definition.RelativeVirtualAddress).GetILBytes()!
                    : [0xFE, 0x24];
                int rva = emitted.MetadataReader.GetMethodDefinition(handle).RelativeVirtualAddress;
                emitted.GetSectionData(rva, data => Assert.Equal(expected, MethodBodyBlock.Create(data).GetILBytes()));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [ConditionalTheory(typeof(TestPaths), nameof(TestPaths.IsBrowserWasmTarget))]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadyToRunProfilesVirtualAndInterfaceReceivers(bool classProfiling)
    {
        string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            string input = CompileCallbackAssembly("""
                public interface ITarget { int Run(); }
                public abstract class Target { public abstract int Run(); }
                public sealed class Hot : Target, ITarget
                {
                    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
                    public override int Run() => 5;
                }
                public static class Callbacks
                {
                    public static int ViaInterface(ITarget target) => target.Run() + 1;
                    public static int ViaVirtual(Target target, int? value, out object boxed)
                    {
                        int result = target.Run();
                        boxed = value;
                        return result + 1;
                    }
                }
                """, Path.Combine(directory, "ReceiverProfile.dll"), optimize: true);
            string listing = Path.Combine(directory, "receiver.jit.txt");
            R2RCompilationResult result = new R2RDriver(_output).Compile(
            [
                input, "--reference", Path.Combine(TestPaths.LibrariesDir, "*.dll"),
                "--targetos", "browser", "--targetarch", "wasm", "--pgo-instrumentation",
                "--optimize", "--parallelism", "1",
                "--codegenopt:JitProfileCasts=0", $"--codegenopt:JitClassProfiling={(classProfiling ? 1 : 0)}",
                "--codegenopt:JitDisasm=Callbacks:*", $"--codegenopt:JitStdOutFile={listing}",
                "--out", Path.Combine(directory, "receiver.wasm"),
            ]);
            Assert.True(result.Success, result.StandardOutput + result.StandardError);
            string disassembly = File.ReadAllText(listing);
            Assert.Contains("; Assembly listing for method Callbacks:ViaInterface", disassembly);
            Assert.Contains("; Assembly listing for method Callbacks:ViaVirtual", disassembly);
            Assert.Equal(classProfiling ? 2 : 0, Regex.Matches(disassembly, @"\bCORINFO_HELP_CLASSPROFILE64\b").Count);
            Assert.DoesNotContain("CORINFO_HELP_VTABLEPROFILE", disassembly);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsBrowserWasmTarget))]
    public void ReadyToRunProfilesDelegateTargets()
    {
        string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            string input = CompileCallbackAssembly("""
                public delegate int Callback(int value);
                public sealed class Target
                {
                    public int Hot(int value) => value + 731;
                }
                public static class Callbacks
                {
                    public static int Invoke(Callback callback, int value) => callback(value) ^ 1;
                }
                """, Path.Combine(directory, "DelegateProfile.dll"), optimize: true);
            ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext(input);
            EcmaModule module = (EcmaModule)context.GetModuleForSimpleName("DelegateProfile");
            EcmaMethod method = (EcmaMethod)module.GetType(""u8, "Callbacks"u8).GetMethod("Invoke"u8, null);
            List<CompilerPgo.PgoSchemaElem> schema =
            [
                new() { InstrumentationKind = CompilerPgo.PgoInstrumentationKind.BasicBlockLongCount, Count = 1, DataLong = 5 },
            ];
            string producer = CompileCountProfile(input, context, method, schema, directory, "--pgo-instrumentation");
            Assert.Contains("CORINFO_HELP_DELEGATEPROFILE64", producer);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [ConditionalFact(typeof(TestPaths), nameof(TestPaths.IsBrowserWasmTarget))]
    public void PgoInstrumentationSkipsTaskReturningThunk()
    {
        string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            string input = CompileCallbackAssembly("""
                using System.Threading.Tasks;

                public static class Callbacks
                {
                    public static async Task<int> Run()
                    {
                        await Task.Yield();
                        return 42;
                    }

                    public static int Increment(int value) => value + 1;
                }
                """, Path.Combine(directory, "AsyncProfile.dll"), optimize: true, runtimeAsync: true);
            ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext(input);
            var module = (EcmaModule)context.GetModuleForSimpleName("AsyncProfile");
            MetadataType callbacks = module.GetType(""u8, "Callbacks"u8);
            var thunk = (EcmaMethod)callbacks.GetMethod("Run"u8, null);
            Assert.True(thunk.IsAsync);
            string thunkListing = CompileCountProfile(input, context, thunk, [], directory, "--pgo-instrumentation");
            Assert.Contains("; Assembly listing for method Callbacks:Run", thunkListing);
            Assert.False(HasPgoFixup("Run"));

            var ordinary = (EcmaMethod)callbacks.GetMethod("Increment"u8, null);
            CompileCountProfile(input, context, ordinary, [], directory, "--pgo-instrumentation");
            Assert.True(HasPgoFixup("Increment"));

            bool HasPgoFixup(string methodName)
            {
                var resolver = new SimpleAssemblyResolver(Directory.EnumerateFiles(TestPaths.LibrariesDir, "*.dll").Append(input));
                var reader = new ReadyToRunReader(resolver, Path.Combine(directory, "profile.wasm"));
                return reader.ImportSections.SelectMany(section => section.Entries)
                    .Any(entry => entry.Signature.FixupKind == ReadyToRunFixupKind.PgoInstrumentationData &&
                        entry.Signature.ToString(new()).Contains($"Callbacks.{methodName}(", StringComparison.Ordinal));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ReadyToRunGuardsVirtualAndInterfaceReceiversFromProfile()
    {
        string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            string input = CompileCallbackAssembly("""
                public interface ITarget { int Run(); }
                public abstract class Target { public abstract int Run(); }
                public sealed class Hot : Target, ITarget
                {
                    public override int Run() => 719;
                }
                public static class Callbacks
                {
                    public static int ViaInterface(ITarget target) => target.Run() + 1;
                    public static int ViaVirtual(Target target, int? value, out object boxed)
                    {
                        int result = target.Run();
                        boxed = value;
                        return result + 1;
                    }
                }
                """, Path.Combine(directory, "ReceiverProfile.dll"), optimize: true);
            ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext(input);
            EcmaModule module = (EcmaModule)context.GetModuleForSimpleName("ReceiverProfile");
            TypeDesc hot = module.GetType(""u8, "Hot"u8);
            foreach (bool interfaceCall in new[] { true, false })
            {
                EcmaMethod method = (EcmaMethod)module.GetType(""u8, "Callbacks"u8)
                    .GetMethod(interfaceCall ? "ViaInterface"u8 : "ViaVirtual"u8, null);
                int callOffset = Array.IndexOf(Internal.IL.EcmaMethodIL.Create(method).GetILBytes(), (byte)ILOpCode.Callvirt);
                Assert.True(callOffset >= 0);
                const int ClassFlag = unchecked((int)0x80000000);
                const int InterfaceFlag = 0x40000000;
                int flags = ClassFlag | InterfaceFlag;
                string profiled = CompileCountProfile(input, context, method,
                [
                    new() { InstrumentationKind = CompilerPgo.PgoInstrumentationKind.BasicBlockLongCount, Count = 1, DataLong = 5 },
                    new() { InstrumentationKind = CompilerPgo.PgoInstrumentationKind.HandleHistogramLongCount,
                        ILOffset = callOffset, Other = flags, Count = 1, DataLong = 5 },
                    new() { InstrumentationKind = CompilerPgo.PgoInstrumentationKind.HandleHistogramTypes,
                        ILOffset = callOffset, Other = flags, Count = 1, DataObject = new object[] { hot } },
                ], directory);
                Assert.Contains("; ReadyToRun compilation", profiled);
                AssertGuardedCall(profiled, 719);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ReadyToRunGuardsDelegateTargetsFromProfile()
    {
        string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            string input = CompileCallbackAssembly("""
                public delegate int Callback(int value);
                public sealed class Target
                {
                    public int Hot(int value) => value + 731;
                }
                public static class Callbacks
                {
                    public static int Invoke(Callback callback, int value) => callback(value) ^ 1;
                }
                """, Path.Combine(directory, "DelegateProfile.dll"), optimize: true);
            ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext(input);
            EcmaModule module = (EcmaModule)context.GetModuleForSimpleName("DelegateProfile");
            EcmaMethod method = (EcmaMethod)module.GetType(""u8, "Callbacks"u8).GetMethod("Invoke"u8, null);
            MethodDesc target = module.GetType(""u8, "Target"u8).GetMethod("Hot"u8, null);
            int callOffset = Array.IndexOf(Internal.IL.EcmaMethodIL.Create(method).GetILBytes(), (byte)ILOpCode.Callvirt);
            Assert.True(callOffset >= 0);

            const int DelegateFlag = 0x20000000;
            string consumer = CompileCountProfile(input, context, method,
            [
                new() { InstrumentationKind = CompilerPgo.PgoInstrumentationKind.BasicBlockLongCount, Count = 1, DataLong = 5 },
                new() { InstrumentationKind = CompilerPgo.PgoInstrumentationKind.HandleHistogramLongCount,
                    ILOffset = callOffset, Other = DelegateFlag, Count = 1, DataLong = 5 },
                new() { InstrumentationKind = CompilerPgo.PgoInstrumentationKind.HandleHistogramMethods,
                    ILOffset = callOffset, Other = DelegateFlag, Count = 5, DataObject = new object[] { target, target, target, target, target } },
            ], directory);
            AssertGuardedCall(consumer, 731);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void AssertGuardedCall(string listing, int inlinedTargetConstant)
    {
        Assert.Matches($@"(?m)\bi32\.const {inlinedTargetConstant}[ \t]*\r?$", listing);
        Assert.Matches(@"(?m)\bcall_indirect\b", listing);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CastProfileDoesNotRequireUnreferencedTypes(bool localType)
    {
        string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            const string Sample = """
                public sealed class Sample : System.IDisposable
                {
                    public void Dispose() { }
                }
                """;
            const string Caller = """
                public static class Callbacks
                {
                    public static System.IDisposable Cast(object input) => input as System.IDisposable;
                }
                """;
            string input = CompileCallbackAssembly(localType ? Caller + Sample : Caller,
                Path.Combine(directory, "CastProfile.dll"), optimize: true);
            string sample = localType ? input : CompileCallbackAssembly(Sample, Path.Combine(directory, "ExternalSample.dll"));
            ReadyToRunCompilerContext context = localType ? WasmTestHelpers.CreateContext(input) : WasmTestHelpers.CreateContext(input, sample);
            EcmaModule module = (EcmaModule)context.GetModuleForSimpleName("CastProfile");
            EcmaMethod method = (EcmaMethod)module.GetType(""u8, "Callbacks"u8).GetMethod("Cast"u8, null);
            TypeDesc sampledType = ((EcmaModule)context.GetModuleForSimpleName(Path.GetFileNameWithoutExtension(sample)))
                .GetType(""u8, "Sample"u8);
            int castOffset = Array.IndexOf(Internal.IL.EcmaMethodIL.Create(method).GetILBytes(), (byte)ILOpCode.Isinst);
            Assert.True(castOffset >= 0);
            const int ClassFlag = unchecked((int)0x80000000);
            List<CompilerPgo.PgoSchemaElem> schema =
            [
                new() { InstrumentationKind = CompilerPgo.PgoInstrumentationKind.BasicBlockLongCount, Count = 1, DataLong = 5 },
                new() { InstrumentationKind = CompilerPgo.PgoInstrumentationKind.HandleHistogramLongCount,
                    ILOffset = castOffset, Other = ClassFlag, Count = 1, DataLong = 5 },
                new() { InstrumentationKind = CompilerPgo.PgoInstrumentationKind.HandleHistogramTypes,
                    ILOffset = castOffset, Other = ClassFlag, Count = 5,
                    DataObject = new object[] { sampledType, sampledType, sampledType, sampledType, sampledType } },
            ];
            string listing = CompileCountProfile(input, context, method, schema, directory,
                "--reference", sample);
            Assert.Contains("; ReadyToRun compilation", listing);
            Assert.Contains("CORINFO_HELP_ISINSTANCEOF", listing);
            Assert.Contains("; with Static PGO: fgCalledCount is 5", listing);
            Assert.Equal(localType, Regex.IsMatch(listing, @"(?m)\bi32\.eq[ \t]*\r?$"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private string CompileCountProfile(string input, ReadyToRunCompilerContext context, EcmaMethod method,
        List<CompilerPgo.PgoSchemaElem> schema, string directory, params string[] instrumentationOptions)
    {
        string profile = Path.Combine(directory, "profile.mibc");
        WriteProfile(context, method, schema, profile);
        string listingPath = Path.Combine(directory, "profile.jit.txt");
        string methodName = method.Name.ToString();
        R2RCompilationResult result = new R2RDriver(_output).Compile(
        [
            input,
            "--reference", Path.Combine(TestPaths.LibrariesDir, "*.dll"),
            "--targetos", TestPaths.TargetOS,
            "--targetarch", TestPaths.TargetArchitecture,
            "--obj-format", "wasm",
            "--optimize",
            "--parallelism", "1",
            "--singlemethodtypename", $"Callbacks, {method.Module.Assembly.GetName().Name}",
            "--singlemethodname", methodName,
            "-m", profile,
            $"--codegenopt:JitDisasm=Callbacks:{methodName}",
            $"--codegenopt:JitStdOutFile={listingPath}",
            "--out", Path.Combine(directory, "profile.wasm"),
            .. instrumentationOptions,
        ]);
        Assert.True(result.Success, result.StandardOutput + result.StandardError);

        return File.ReadAllText(listingPath);
    }

    private static void WriteProfile(ReadyToRunCompilerContext context, EcmaMethod method,
        List<CompilerPgo.PgoSchemaElem> schema, string profile)
    {
        string assemblyName = method.Module.Assembly.GetName().Name;
        TypeSystemMetadataEmitter metadata = new(new AssemblyNameInfo("profile.mibc"), context);
        metadata.AllowUseOfAddGlobalMethod();
        InstructionEncoder group = new(new BlobBuilder());
        group.OpCode(ILOpCode.Ldtoken);
        group.Token(metadata.GetMethodRef(method));
        group.LoadString(metadata.GetUserStringHandle("InstrumentationDataStart"));
        CompilerPgo.PgoProcessor.EncodePgoData<object, object>(schema,
            new ProfileEmitter(metadata, group), emitAllElementsUnconditionally: true);
        group.OpCode(ILOpCode.Pop);
        MethodDefinitionHandle groupHandle = metadata.AddGlobalMethod($"Assemblies_{assemblyName}", group, 8);
        InstructionEncoder dictionary = new(new BlobBuilder());
        dictionary.LoadString(metadata.GetUserStringHandle($"{assemblyName};"));
        dictionary.OpCode(ILOpCode.Ldtoken);
        dictionary.Token(groupHandle);
        dictionary.OpCode(ILOpCode.Pop);
        metadata.AddGlobalMethod("AssemblyDictionary", dictionary, 8);
        using FileStream stream = File.Create(profile);
        metadata.SerializeToStream(stream);
    }

    private sealed class ProfileEmitter : CompilerPgo.IPgoEncodedValueEmitter<object, object>
    {
        private readonly TypeSystemMetadataEmitter _metadata;
        private readonly InstructionEncoder _il;

        public ProfileEmitter(TypeSystemMetadataEmitter metadata, InstructionEncoder il)
        {
            _metadata = metadata;
            _il = il;
        }

        public void EmitLong(long value, long previousValue)
        {
            if (value is >= int.MinValue and <= int.MaxValue)
                _il.LoadConstantI4((int)value);
            else
                _il.LoadConstantI8(value);
        }

        public void EmitType(object type, object previousValue)
        {
            _il.OpCode(ILOpCode.Ldtoken);
            _il.Token(_metadata.GetTypeRef(Assert.IsAssignableFrom<TypeDesc>(type)));
        }

        public void EmitMethod(object method, object previousValue)
        {
            _il.OpCode(ILOpCode.Ldtoken);
            _il.Token(_metadata.GetMethodRef(Assert.IsAssignableFrom<MethodDesc>(method)));
        }

        public bool EmitDone()
        {
            _il.LoadString(_metadata.GetUserStringHandle("InstrumentationDataEnd"));
            return true;
        }
    }

    [Theory]
    [InlineData(0, -1, 1)]
    [InlineData(1, -3, 1)]
    [InlineData(31, -63, 1)]
    [InlineData(32, -65, 2)]
    [InlineData(4095, -8191, 2)]
    [InlineData(4096, -8193, 3)]
    [InlineData(1073741823, -2147483647, 5)]
    public unsafe void ManagedHelperFrameIdentityRelocation(int index, int identity, int encodedSize)
    {
        Assert.Equal(identity, checked(-(index * 2 + 1)));
        Assert.Equal((uint)index, (~(uint)identity) >> 1);
        RelocType type = RelocType.WASM_METHOD_FRAME_IDENTITY_SLEB;
        Assert.True(Relocation.IsVariableLength(type));
        Assert.Equal(5, Relocation.GetSize(type));
        Assert.Equal(encodedSize, Relocation.ActualSize(type, identity));
        byte[] buffer = new byte[Relocation.GetSize(type)];
        fixed (byte* bytes = buffer)
        {
            Relocation.WriteValue(type, bytes, identity);
            Assert.Equal(identity, Relocation.ReadValue(type, bytes));
            Assert.Equal(encodedSize, Relocation.WriteVariableLengthValue(type, bytes, identity));
            Assert.Equal(identity, Relocation.ReadValue(type, bytes));
        }
    }

    [Theory]
    [InlineData("Byte", false)]
    [InlineData("Int16", false)]
    [InlineData("Int64", false)]
    [InlineData("Byte", true)]
    [InlineData("Int16", true)]
    [InlineData("Int64", true)]
    public void ClosedStaticDelegateSignaturePreservesArgumentLayout(string underlyingType, bool returnsStruct)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        TypeDesc objectType = context.GetWellKnownType(WellKnownType.Object);
        DefType nullableType = context.SystemModule.GetType("System"u8, "Nullable`1"u8)
            .MakeInstantiatedType(GetSystemType(context, underlyingType));
        TypeDesc returnType = returnsStruct ? MakeAlignedEightBlob(context, 16) : objectType;
        MethodSignature invokeSignature = new MethodSignature(0, 0, returnType, [objectType, objectType, nullableType]);

        MethodSignature targetSignature = WasmLowering.GetClosedStaticDelegateTargetSignature(invokeSignature);
        Assert.True(targetSignature.IsStatic);
        Assert.Same(returnType, targetSignature.ReturnType);
        Assert.Equal(4, targetSignature.Length);
        Assert.Same(objectType, targetSignature[0]);
        for (int argumentIndex = 0; argumentIndex < invokeSignature.Length; argumentIndex++)
        {
            Assert.Same(invokeSignature[argumentIndex], targetSignature[argumentIndex + 1]);
        }

        WasmSignature lowered = WasmLowering.GetSignature(targetSignature, WasmLowering.LoweringFlags.None);
        Assert.Equal($"{(returnsStruct ? "S16" : "i")}iiiS{nullableType.InstanceFieldSize.AsInt}p", lowered.SignatureString);
        Assert.Equal(returnsStruct ? 7 : 6, lowered.FuncType.Params.Types.Length);
        MethodSignature raised = WasmLowering.RaiseSignature(lowered, context);
        Assert.Equal(GetArgumentOffsets(context, targetSignature), GetArgumentOffsets(context, raised));
        Assert.Equal(new[] { 0, 8, 16, 24 }, GetArgumentOffsets(context, targetSignature));
    }

    [Theory]
    [InlineData(WasmLowering.LoweringFlags.None, "viiS16p", 5)]
    [InlineData(WasmLowering.LoweringFlags.HasGenericContextArg, "viiiS16p", 6)]
    [InlineData(WasmLowering.LoweringFlags.IsAsyncCall, "vaiiS16p", 6)]
    [InlineData(WasmLowering.LoweringFlags.HasGenericContextArg | WasmLowering.LoweringFlags.IsAsyncCall, "viaiiS16p", 7)]
    public void ClosedStaticDelegateSignaturePreservesHiddenArguments(WasmLowering.LoweringFlags flags, string expectedSignature, int expectedParameters)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        MethodSignature invokeSignature = new MethodSignature(0, 0, context.GetWellKnownType(WellKnownType.Void),
            [context.GetWellKnownType(WellKnownType.Int32), MakeAlignedEightBlob(context, 16)]);

        MethodSignature targetSignature = WasmLowering.GetClosedStaticDelegateTargetSignature(invokeSignature);
        WasmSignature lowered = WasmLowering.GetSignature(targetSignature, flags);

        Assert.Equal(expectedSignature, lowered.SignatureString);
        Assert.Equal(expectedParameters, lowered.FuncType.Params.Types.Length);
        Assert.True(lowered.FuncType.Returns.Types.IsEmpty);
    }

    /// <summary>
    /// Without an async continuation the generic context occupies the slot of a leading pointer argument,
    /// and callers rely on that: InitHelpers.CallClassConstructor calls a shared generic class constructor
    /// as delegate*&lt;void*, void&gt;. Both shapes must produce the same thunk key.
    /// </summary>
    [Theory]
    [InlineData(false, false, false, "vip")]
    [InlineData(false, false, true, "viip")]
    [InlineData(true, false, true, "vTiip")]
    [InlineData(false, true, true, "S16iip")]
    [InlineData(true, true, true, "S16Tiip")]
    public void GenericContextEncodesAsLeadingPointerArgument(bool hasThis, bool returnsStruct, bool hasArgument, string expectedSignature)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        TypeDesc returnType = returnsStruct ? MakeAlignedEightBlob(context, 16) : context.GetWellKnownType(WellKnownType.Void);
        MethodSignatureFlags flags = hasThis ? MethodSignatureFlags.None : MethodSignatureFlags.Static;
        TypeDesc[] arguments = hasArgument ? [context.GetWellKnownType(WellKnownType.Int32)] : [];
        MethodSignature withContext = new MethodSignature(flags, 0, returnType, arguments);
        MethodSignature withPointer = new MethodSignature(flags, 0, returnType, [context.GetWellKnownType(WellKnownType.IntPtr), .. arguments]);

        Assert.Equal(expectedSignature, WasmLowering.GetSignature(withContext, WasmLowering.LoweringFlags.HasGenericContextArg).SignatureString);
        Assert.Equal(expectedSignature, WasmLowering.GetSignature(withPointer, WasmLowering.LoweringFlags.None).SignatureString);
    }

    [Theory]
    [InlineData(false, false, WasmLowering.LoweringFlags.HasGenericContextArg | WasmLowering.LoweringFlags.IsAsyncCall, "iiaip",
        "GenericContext@8:1 AsyncContinuation@16:2 Argument@24:3")]
    [InlineData(true, false, WasmLowering.LoweringFlags.HasGenericContextArg | WasmLowering.LoweringFlags.IsAsyncCall, "iTiaip",
        "This@8:1 GenericContext@16:2 AsyncContinuation@24:3 Argument@32:4")]
    [InlineData(false, true, WasmLowering.LoweringFlags.HasGenericContextArg | WasmLowering.LoweringFlags.IsAsyncCall, "S16iaip",
        "RetBuf@-1:1 GenericContext@8:2 AsyncContinuation@16:3 Argument@24:4")]
    [InlineData(true, true, WasmLowering.LoweringFlags.HasGenericContextArg | WasmLowering.LoweringFlags.IsAsyncCall, "S16Tiaip",
        "This@8:1 RetBuf@-1:2 GenericContext@16:3 AsyncContinuation@24:4 Argument@32:5")]
    [InlineData(false, false, WasmLowering.LoweringFlags.IsAsyncCall, "iaip",
        "AsyncContinuation@8:1 Argument@16:2")]
    [InlineData(false, false, WasmLowering.LoweringFlags.HasGenericContextArg, "iiip",
        "Argument@8:1 Argument@16:2")]
    [InlineData(true, false, WasmLowering.LoweringFlags.HasGenericContextArg, "iTiip",
        "This@8:1 Argument@16:2 Argument@24:3")]
    [InlineData(false, false, WasmLowering.LoweringFlags.None, "iip",
        "Argument@8:1")]
    [InlineData(false, false, WasmLowering.LoweringFlags.IsUnmanagedCallersOnly, "ii",
        "Argument@8:0")]
    [InlineData(false, true, WasmLowering.LoweringFlags.IsUnmanagedCallersOnly, "S16i",
        "RetBuf@-1:0 Argument@8:1")]
    public void WasmThunkArgLayoutFollowsSignatureOrder(bool hasThis, bool returnsStruct, WasmLowering.LoweringFlags flags, string expectedSignature, string expectedArgs)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        TypeDesc int32 = context.GetWellKnownType(WellKnownType.Int32);
        TypeDesc returnType = returnsStruct ? MakeAlignedEightBlob(context, 16) : int32;
        MethodSignature signature = new MethodSignature(hasThis ? MethodSignatureFlags.None : MethodSignatureFlags.Static, 0, returnType, [int32]);

        WasmSignature lowered = WasmLowering.GetSignature(signature, flags);
        Assert.Equal(expectedSignature, lowered.SignatureString);
        Assert.Equal(expectedArgs.Contains("GenericContext"), WasmLowering.HasGenericContextBeforeAsync(lowered, context));

        // The interpreter and the method's GC ref map expect [this][generic context][async continuation][args].
        WasmThunkArgLayout layout = new WasmThunkArgLayout(lowered, context);
        Assert.Equal(expectedArgs, string.Join(" ", layout.Args.Select(arg => $"{arg.Kind}@{arg.Offset}:{arg.WasmParamIndex}")));
        Assert.All(layout.Args, arg => Assert.Equal(1, arg.WasmParamCount));
        Assert.Equal(layout.IsUnmanaged ? -1 : lowered.FuncType.Params.Types.Length - 1, layout.PortableEntrypointParamIndex);
    }

    [Fact]
    public void WasmThunkArgLayoutDescribesUnmanagedSignatures()
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        TypeDesc int128 = InstantiateMultiSlotType(context, Int128Type);
        MethodSignature signature = new MethodSignature(MethodSignatureFlags.Static | MethodSignatureFlags.UnmanagedCallingConvention, 0,
            context.GetWellKnownType(WellKnownType.Void),
            [context.GetWellKnownType(WellKnownType.Int64), MakeAlignedEightBlob(context, 16), int128]);

        WasmSignature lowered = WasmLowering.GetSignature(signature, WasmLowering.LoweringFlags.IsUnmanagedCallersOnly);
        Assert.Equal("vlS16l2", lowered.SignatureString);

        WasmThunkArgLayout layout = new WasmThunkArgLayout(lowered, context);
        Assert.True(layout.IsUnmanaged);
        Assert.Equal(-1, layout.PortableEntrypointParamIndex);
        Assert.Equal(
            new[]
            {
                (8, 0, 1, WasmValueType.I64, 0),
                (16, 1, 1, WasmValueType.I32, 16),
                (40, 2, 2, WasmValueType.I64, 0),
            },
            layout.Args.Select(arg => (arg.Offset, arg.WasmParamIndex, arg.WasmParamCount, arg.WasmType, arg.IndirectStructSize)));

        WasmSignature empty = WasmLowering.GetSignature(MakeStaticVoidSignature(context), WasmLowering.LoweringFlags.IsUnmanagedCallersOnly);
        Assert.Equal("v", empty.SignatureString);
        Assert.Empty(new WasmThunkArgLayout(empty, context).Args);
    }

    [Fact]
    public void WasmThunkArgLayoutDescribesMultiSlotAndIndirectArguments()
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        TypeDesc int64 = context.GetWellKnownType(WellKnownType.Int64);
        TypeDesc int128 = InstantiateMultiSlotType(context, Int128Type);
        TypeDesc blob = MakeAlignedEightBlob(context, 16);
        MethodSignature signature = MakeStaticVoidSignature(context, int64, int128, blob, context.GetWellKnownType(WellKnownType.Int32));

        WasmSignature lowered = WasmLowering.GetSignature(signature, WasmLowering.LoweringFlags.None);
        Assert.Equal("vll2S16ip", lowered.SignatureString);

        WasmThunkArgLayout layout = new WasmThunkArgLayout(lowered, context);
        Assert.Equal(
            new[]
            {
                (8, 1, 1, WasmValueType.I64, 0),
                (24, 2, 2, WasmValueType.I64, 0),
                (40, 4, 1, WasmValueType.I32, 16),
                (56, 5, 1, WasmValueType.I32, 0),
            },
            layout.Args.Select(arg => (arg.Offset, arg.WasmParamIndex, arg.WasmParamCount, arg.WasmType, arg.IndirectStructSize)));
        Assert.All(layout.Args, arg => Assert.Equal(WasmThunkArgKind.Argument, arg.Kind));
        Assert.True(layout.Args[1].IsMultiSlot);
        Assert.True(layout.Args[2].IsIndirectStruct);
        Assert.Equal(6, layout.PortableEntrypointParamIndex);
    }

    /// <summary>
    /// The delay-load GC ref map for a call is computed from the callee's <see cref="MethodDesc"/>, while the Wasm
    /// import thunk that spills the arguments during the fixup only has the callee's Wasm signature. Both must agree
    /// on every argument location, or a GC during the fixup reports the wrong slots.
    /// </summary>
    [Theory]
    [InlineData("FromResult", true, false)]
    [InlineData("FromResult", true, true)]
    [InlineData("StartNew", true, true)]
    [InlineData("Delay", false, true)]
    public void WasmThunkArgLayoutMatchesCallRefMapLayout(string methodName, bool sharedGeneric, bool asyncVariant)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        MethodDesc method = GetTaskReturningCoreLibMethod(context, methodName);
        if (sharedGeneric)
        {
            method = method.MakeInstantiatedMethod(context.CanonType);
        }

        if (asyncVariant)
        {
            method = context.GetAsyncVariantMethod(method);
        }

        Assert.Equal(sharedGeneric, method.RequiresInstArg());
        Assert.Equal(asyncVariant, method.IsAsyncCall());

        WasmSignature lowered = WasmLowering.GetSignature(method.Signature, WasmLowering.GetLoweringFlags(method));
        var (callRefMapIterator, transitionBlock) = GCRefMapBuilder.BuildCallRefMapArgIterator(method, isUnboxingStub: false);

        List<int> callRefMapOffsets = new();
        if (callRefMapIterator.HasThis)
        {
            callRefMapOffsets.Add(transitionBlock.ThisOffset);
        }

        if (callRefMapIterator.HasParamType)
        {
            callRefMapOffsets.Add(callRefMapIterator.GetParamTypeArgOffset());
        }

        if (callRefMapIterator.HasAsyncContinuation)
        {
            callRefMapOffsets.Add(callRefMapIterator.GetAsyncContinuationArgOffset());
        }

        int argOffset;
        while ((argOffset = callRefMapIterator.GetNextOffset()) != TransitionBlock.InvalidOffset)
        {
            callRefMapOffsets.Add(argOffset);
        }

        // Without an async continuation the generic context stays the first explicit argument, in the same slot.
        WasmThunkArgLayout layout = new WasmThunkArgLayout(lowered, context);
        Assert.Equal(sharedGeneric && asyncVariant, layout.Args.Any(arg => arg.Kind == WasmThunkArgKind.GenericContext));
        Assert.Equal(callRefMapOffsets, layout.Args.Where(arg => arg.Kind != WasmThunkArgKind.RetBuf).Select(arg => arg.Offset));
    }

    private static MethodDesc GetTaskReturningCoreLibMethod(ReadyToRunCompilerContext context, string methodName)
    {
        MetadataType type = methodName == "StartNew"
            ? context.SystemModule.GetType("System.Threading.Tasks"u8, "TaskFactory"u8)
            : context.SystemModule.GetType("System.Threading.Tasks"u8, "Task"u8);
        foreach (MethodDesc method in type.GetMethods())
        {
            if ((method.Name.ToString() == methodName) && (method.Signature.Length == 1) && (method.HasInstantiation == (methodName != "Delay")) &&
                ((methodName != "Delay") || method.Signature[0].IsWellKnownType(WellKnownType.Int32)))
            {
                return method;
            }
        }

        throw new InvalidOperationException($"No single-argument {type.Name.ToString()}.{methodName} overload in System.Private.CoreLib");
    }

    [Theory]
    [InlineData(MethodSignatureFlags.None, "iip")]
    [InlineData(MethodSignatureFlags.CallingConventionVarargs, "iip")]
    [InlineData(MethodSignatureFlags.UnmanagedCallingConventionCdecl, "ii")]
    [InlineData(MethodSignatureFlags.UnmanagedCallingConventionStdCall, "ii")]
    [InlineData(MethodSignatureFlags.UnmanagedCallingConventionThisCall, "ii")]
    [InlineData(MethodSignatureFlags.UnmanagedCallingConvention, "ii")]
    public void SignatureCallingConventionSelectsLowering(MethodSignatureFlags callingConvention, string expectedSignature)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        TypeDesc int32Type = context.GetWellKnownType(WellKnownType.Int32);
        MethodSignature signature = new MethodSignature(callingConvention | MethodSignatureFlags.Static, 0, int32Type, [int32Type]);

        Assert.Equal(expectedSignature, WasmLowering.GetSignature(signature, WasmLowering.LoweringFlags.None).SignatureString);
    }

    [Theory]
    [InlineData(MethodSignatureFlags.None)]
    [InlineData(MethodSignatureFlags.CallingConventionVarargs)]
    [InlineData(MethodSignatureFlags.UnmanagedCallingConventionCdecl)]
    public void ClosedStaticDelegateSignaturePreservesCallingConvention(MethodSignatureFlags flags)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        TypeDesc objectType = context.GetWellKnownType(WellKnownType.Object);
        MethodSignature invokeSignature = new MethodSignature(flags, 0, objectType, [objectType]);

        MethodSignature targetSignature = WasmLowering.GetClosedStaticDelegateTargetSignature(invokeSignature);

        Assert.Equal(flags | MethodSignatureFlags.Static, targetSignature.Flags);
        Assert.Same(objectType, targetSignature.ReturnType);
        Assert.Same(objectType, targetSignature[0]);
        Assert.Same(objectType, targetSignature[1]);
    }

    public static TheoryData<string, WellKnownType> V128Types()
    {
        TheoryData<string, WellKnownType> data = new();

        foreach (string vectorType in new[] { Vector128OfT, VectorOfT })
        {
            foreach (WellKnownType elementType in new[]
                     {
                         WellKnownType.Byte, WellKnownType.Int16, WellKnownType.Int32,
                         WellKnownType.Int64, WellKnownType.Single, WellKnownType.Double,
                     })
            {
                data.Add(vectorType, elementType);
            }
        }

        return data;
    }

    /// <summary>
    /// Every type the wasm ABI passes as a <c>v128</c> must be 16-byte aligned. Both this compiler
    /// and the runtime align an argument slot by the argument type's own alignment, so an
    /// under-aligned vector silently disagrees with the frame the runtime builds for the same method.
    /// </summary>
    [Theory]
    [MemberData(nameof(V128Types))]
    public void WasmV128TypesAre16ByteAligned(string vectorType, WellKnownType elementType)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        DefType instantiated = InstantiateVector(context, vectorType, elementType);

        Assert.Equal(16, instantiated.InstanceFieldSize.AsInt);
        Assert.Equal(16, instantiated.InstanceFieldAlignment.AsInt);
        Assert.Equal(WasmValueType.V128, WasmLowering.LowerType(instantiated));
    }

    /// <summary>
    /// A v128 argument must start on a 16-byte boundary. <see cref="System.Numerics.Vector{T}"/>
    /// previously kept the 8-byte alignment from its metadata layout and produced <c>[0, 8, 24]</c>.
    /// </summary>
    [Theory]
    [InlineData(Vector128OfT)]
    [InlineData(VectorOfT)]
    public void WasmV128ArgumentsStartOn16ByteBoundaries(string vectorType)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        TypeDesc int32 = context.GetWellKnownType(WellKnownType.Int32);

        MethodSignature signature = MakeStaticVoidSignature(
            context,
            context.GetWellKnownType(WellKnownType.Int64),
            InstantiateVector(context, vectorType, WellKnownType.Int32),
            int32.MakeByRefType());

        Assert.Equal(new[] { 0, 16, 32 }, GetArgumentOffsets(context, signature));
    }

    /// <summary>
    /// Only vectors that are exactly 16 bytes are a <c>v128</c>; the rest use the generic struct ABI.
    /// </summary>
    [Theory]
    [InlineData(Vector64OfT)]
    [InlineData(Vector256OfT)]
    [InlineData(Vector512OfT)]
    public void OtherSimdWidthsAreNotV128(string vectorType)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        DefType instantiated = InstantiateVector(context, vectorType, WellKnownType.Int32);

        Assert.NotEqual(16, instantiated.InstanceFieldSize.AsInt);
        Assert.NotEqual(WasmValueType.V128, WasmLowering.LowerType(instantiated));
    }

    /// <summary>
    /// The 'V' encoding says nothing about which vector type produced it, so raising must resolve the
    /// same type regardless of what lowering saw first. The wasm R2R-to-interpreter thunk derives its
    /// whole frame layout from the raised signature.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(Vector128OfT)]
    [InlineData(VectorOfT)]
    public void RaisingV128SignatureIsIndependentOfLoweringOrder(string? loweredFirst)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();

        if (loweredFirst is not null)
        {
            WasmLowering.GetSignature(
                MakeStaticVoidSignature(context, InstantiateVector(context, loweredFirst, WellKnownType.Int32)),
                WasmLowering.LoweringFlags.None);
        }

        MethodSignature signature = MakeStaticVoidSignature(
            context,
            context.GetWellKnownType(WellKnownType.Int64),
            InstantiateVector(context, VectorOfT, WellKnownType.Single),
            context.GetWellKnownType(WellKnownType.Int32).MakeByRefType());

        WasmSignature lowered = WasmLowering.GetSignature(signature, WasmLowering.LoweringFlags.None);
        Assert.Equal("vlVip", lowered.SignatureString);

        MethodSignature raised = WasmLowering.RaiseSignature(lowered, context);
        _output.WriteLine($"lowered '{loweredFirst ?? "(nothing)"}' first; 'V' raised to {raised[1]}");

        Assert.Same(InstantiateVector(context, Vector128OfT, WellKnownType.Byte), raised[1]);
        Assert.Equal(GetArgumentOffsets(context, signature), GetArgumentOffsets(context, raised));
    }

    /// <summary>
    /// Types with no single wasm value type wide enough to hold them are passed by value across
    /// several wasm parameters, matching the wasm C ABI. The signature spells the slot character
    /// followed by the factor by which the type's alignment is elevated above the slot's own.
    /// </summary>
    [Theory]
    [InlineData(Int128Type, "vll2ip", WasmValueType.I64, 2, 16, new[] { 0, 16, 32 })]
    [InlineData(Vector256OfT, "vlV2ip", WasmValueType.V128, 2, 32, new[] { 0, 16, 48 })]
    [InlineData(Vector512OfT, "vlV4ip", WasmValueType.V128, 4, 64, new[] { 0, 16, 80 })]
    public void MultiSlotTypesAreSplitAcrossWasmParameters(
        string typeName, string expectedSignature, WasmValueType slotType, int slotCount, int alignment, int[] expectedOffsets)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        DefType multiSlot = InstantiateMultiSlotType(context, typeName);

        Assert.Equal(alignment, multiSlot.InstanceFieldSize.AsInt);
        Assert.Equal(alignment, multiSlot.InstanceFieldAlignment.AsInt);

        MethodSignature signature = MakeStaticVoidSignature(
            context,
            context.GetWellKnownType(WellKnownType.Int64),
            multiSlot,
            context.GetWellKnownType(WellKnownType.Int32).MakeByRefType());

        WasmSignature lowered = WasmLowering.GetSignature(signature, WasmLowering.LoweringFlags.None);
        Assert.Equal(expectedSignature, lowered.SignatureString);

        // $sp, the i64, the slots, the byref and the portable entrypoint.
        ReadOnlySpan<WasmValueType> parameters = lowered.FuncType.Params.Types;
        Assert.Equal(4 + slotCount, parameters.Length);
        for (int slot = 0; slot < slotCount; slot++)
        {
            Assert.Equal(slotType, parameters[2 + slot]);
        }

        // The argument still occupies a single frame slot. ArgIterator clamps argument alignment to
        // [8, 16], so these land on 16 rather than on their own larger alignment.
        Assert.Equal(expectedOffsets, GetArgumentOffsets(context, signature));
    }

    /// <summary>
    /// The elevation digit says nothing about which type produced it, so raising must resolve one
    /// with the same size and alignment regardless of what lowering saw. The wasm R2R-to-interpreter
    /// thunk derives its whole frame layout from the raised signature.
    /// </summary>
    [Theory]
    [InlineData(Int128Type)]
    [InlineData(UInt128Type)]
    [InlineData(Decimal128Type)]
    [InlineData(Vector256OfT)]
    [InlineData(Vector512OfT)]
    public void RaisingMultiSlotSignaturePreservesArgumentLayout(string typeName)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        DefType multiSlot = InstantiateMultiSlotType(context, typeName);

        // Prime the struct-size cache with an ordinary 8-byte aligned struct of the same size. If
        // the multi-slot classification ever regressed to 'S<N>', raising would resolve to this
        // competitor and the offsets would differ; without it the cache would hand back the
        // multi-slot type itself and the comparison would hold either way.
        MethodSignature competitor = MakeStaticVoidSignature(
            context, MakeAlignedEightBlob(context, multiSlot.InstanceFieldSize.AsInt));
        WasmLowering.GetSignature(competitor, WasmLowering.LoweringFlags.None);

        MethodSignature signature = MakeStaticVoidSignature(
            context,
            context.GetWellKnownType(WellKnownType.Int64),
            multiSlot,
            context.GetWellKnownType(WellKnownType.Int32).MakeByRefType());

        WasmSignature lowered = WasmLowering.GetSignature(signature, WasmLowering.LoweringFlags.None);
        MethodSignature raised = WasmLowering.RaiseSignature(lowered, context);

        Assert.Equal(GetArgumentOffsets(context, signature), GetArgumentOffsets(context, raised));
    }

    /// <summary>
    /// A struct that is merely the same size as a multi-slot type keeps the by-reference
    /// <c>S&lt;N&gt;</c> encoding and a smaller alignment, so sharing an encoding with one would
    /// give the same thunk two different frame layouts.
    /// </summary>
    [Theory]
    [InlineData(2, "vlS16ip", new[] { 0, 8, 24 })]
    [InlineData(4, "vlS32ip", new[] { 0, 8, 40 })]
    public void SameSizedOrdinaryStructsStayByReference(int fieldCount, string expectedSignature, int[] expectedOffsets)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        TypeDesc int64 = context.GetWellKnownType(WellKnownType.Int64);

        // A value tuple of longs is an ordinary multi-field struct of the right size, 8-byte aligned.
        MetadataType tupleType = fieldCount == 2
            ? context.SystemModule.GetType("System"u8, "ValueTuple`2"u8)
            : context.SystemModule.GetType("System"u8, "ValueTuple`4"u8);
        DefType blob = tupleType.MakeInstantiatedType(new Instantiation(Enumerable.Repeat(int64, fieldCount).ToArray()));

        Assert.Equal(fieldCount * 8, blob.InstanceFieldSize.AsInt);
        Assert.Equal(8, blob.InstanceFieldAlignment.AsInt);

        MethodSignature signature = MakeStaticVoidSignature(
            context, int64, blob, context.GetWellKnownType(WellKnownType.Int32).MakeByRefType());

        Assert.Equal(expectedSignature, WasmLowering.GetSignature(signature, WasmLowering.LoweringFlags.None).SignatureString);
        Assert.Equal(expectedOffsets, GetArgumentOffsets(context, signature));
    }

    /// <summary>
    /// Auto-layout structs use the runtime's effective aggregate alignment for argument placement,
    /// which can be smaller than the alignment crossgen uses while laying out their fields.
    /// </summary>
    [Fact]
    public void AutoLayoutStructUsesRuntimeAggregateAlignment()
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        DefType alignedEight = MakeAlignedEightBlob(context, 32);
        DefType int128 = InstantiateMultiSlotType(context, Int128Type);
        DefType autoLayout = MakeValueTuple(context, int128, int128);

        Assert.Equal(32, alignedEight.InstanceFieldSize.AsInt);
        Assert.Equal(8, alignedEight.InstanceFieldAlignment.AsInt);
        Assert.Equal(32, autoLayout.InstanceFieldSize.AsInt);
        Assert.Equal(16, autoLayout.InstanceFieldAlignment.AsInt);
        Assert.Equal(8, CompilerTypeSystemContext.GetClassAlignmentRequirementStatic(autoLayout));

        MethodSignature autoLayoutSignature = MakeProbeSignature(context, autoLayout);
        MethodSignature alignedEightSignature = MakeProbeSignature(context, alignedEight);

        WasmSignature autoLayoutLowered =
            WasmLowering.GetSignature(autoLayoutSignature, WasmLowering.LoweringFlags.None);
        WasmSignature alignedEightLowered =
            WasmLowering.GetSignature(alignedEightSignature, WasmLowering.LoweringFlags.None);

        Assert.Equal("vlS32ip", autoLayoutLowered.SignatureString);
        Assert.Equal("vlS32ip", alignedEightLowered.SignatureString);
        Assert.Equal(new[] { 0, 8, 40 }, GetArgumentOffsets(context, autoLayoutSignature));
        Assert.Equal(
            GetArgumentOffsets(context, autoLayoutSignature),
            GetArgumentOffsets(context, WasmLowering.RaiseSignature(autoLayoutLowered, context)));
        Assert.Equal(
            GetArgumentOffsets(context, alignedEightSignature),
            GetArgumentOffsets(context, WasmLowering.RaiseSignature(alignedEightLowered, context)));
    }

    /// <summary>
    /// Narrow vectors are not multi-slot. <see cref="System.Runtime.Intrinsics.Vector64{T}"/> is a
    /// single <c>ulong</c> field, so it unwraps to a scalar <c>i64</c> rather than to any slot form.
    /// Note the multi-slot widths are named by BYTE SIZE, so 64 there means Vector512, not Vector64.
    /// </summary>
    [Theory]
    [InlineData(Vector64OfT, 8, "vllp")]
    [InlineData(Vector128OfT, 16, "vlVp")]
    public void NarrowVectorsAreNotMultiSlot(string vectorType, int expectedSize, string expectedSignature)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        DefType vector = InstantiateVector(context, vectorType, WellKnownType.Int32);

        Assert.Equal(expectedSize, vector.InstanceFieldSize.AsInt);
        Assert.False(WasmLowering.TryGetMultiSegmentLayout(vector, out _, out _));

        MethodSignature signature = MakeStaticVoidSignature(
            context, context.GetWellKnownType(WellKnownType.Int64), vector);

        Assert.Equal(expectedSignature, WasmLowering.GetSignature(signature, WasmLowering.LoweringFlags.None).SignatureString);
    }

    /// <summary>
    /// A multi-slot type is returned through a hidden buffer and so spells <c>S&lt;N&gt;</c>, but it
    /// must not be remembered as the type that encoding raises to: it re-lowers to its multi-slot
    /// form, so an ordinary same-sized struct parameter would raise with the wrong alignment.
    /// </summary>
    [Theory]
    [InlineData(Int128Type, 2)]
    [InlineData(Vector256OfT, 4)]
    public void MultiSlotReturnDoesNotPoisonTheStructSizeCache(string typeName, int fieldCount)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        TypeDesc int64 = context.GetWellKnownType(WellKnownType.Int64);

        // Lower a method whose return is the multi-slot type; this is what caches by size.
        DefType multiSlot = InstantiateMultiSlotType(context, typeName);
        WasmLowering.GetSignature(
            new MethodSignature(MethodSignatureFlags.Static, 0, multiSlot, Array.Empty<TypeDesc>()),
            WasmLowering.LoweringFlags.None);

        // Now an ordinary struct of the same size, which is only 8-byte aligned.
        MetadataType tupleType = fieldCount == 2
            ? context.SystemModule.GetType("System"u8, "ValueTuple`2"u8)
            : context.SystemModule.GetType("System"u8, "ValueTuple`4"u8);
        DefType blob = tupleType.MakeInstantiatedType(new Instantiation(Enumerable.Repeat(int64, fieldCount).ToArray()));
        Assert.Equal(multiSlot.InstanceFieldSize.AsInt, blob.InstanceFieldSize.AsInt);

        MethodSignature signature = MakeStaticVoidSignature(
            context, int64, blob, context.GetWellKnownType(WellKnownType.Int32).MakeByRefType());

        WasmSignature lowered = WasmLowering.GetSignature(signature, WasmLowering.LoweringFlags.None);
        MethodSignature raised = WasmLowering.RaiseSignature(lowered, context);

        Assert.Equal(GetArgumentOffsets(context, signature), GetArgumentOffsets(context, raised));
    }

    /// <summary>
    /// A vector over an unsupported base type is not ABI-classifiable, so it keeps the struct ABI.
    /// The shared <c>__Canon</c> form reaches this, and a structural walk that ignored the base type
    /// would descend into <c>Vector128</c>'s raw fields and report eight scalar slots for a 512-bit
    /// vector rather than four v128 ones.
    /// </summary>
    [Theory]
    [InlineData(Vector128OfT)]
    [InlineData(Vector256OfT)]
    [InlineData(Vector512OfT)]
    public void VectorsOverUnsupportedBaseTypesAreNotMultiSlot(string vectorType)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        MetadataType openType = (MetadataType)context.SystemModule.GetType(
            "System.Runtime.Intrinsics"u8,
            System.Text.Encoding.UTF8.GetBytes(vectorType));
        DefType overString = openType.MakeInstantiatedType(context.GetWellKnownType(WellKnownType.String));

        Assert.False(WasmLowering.TryGetMultiSegmentLayout(overString, out _, out _));
        Assert.NotEqual(WasmValueType.V128, WasmLowering.LowerType(overString));
    }

    /// <summary>
    /// <see cref="System.Numerics.Decimal128"/> is one of the known CoreLib multi-slot types. It is
    /// 16 bytes and 16-byte aligned to match <c>__int128_t</c>, so it splits into two i64 slots
    /// exactly as <see cref="System.Int128"/> does. Its narrower siblings and the legacy 8-aligned
    /// <see cref="decimal"/> keep the ordinary struct ABI.
    /// </summary>
    [Theory]
    [InlineData("Decimal128", "vll2ip", new[] { 0, 16, 32 })]
    [InlineData("Decimal64", "vllip", new[] { 0, 8, 16 })]
    [InlineData("Decimal32", "vliip", new[] { 0, 8, 16 })]
    public void DecimalFloatingPointTypesFollowTheirAbiShape(string typeName, string expectedSignature, int[] expectedOffsets)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        DefType type = (DefType)context.SystemModule.GetType(
            "System.Numerics"u8, System.Text.Encoding.UTF8.GetBytes(typeName));

        MethodSignature signature = MakeStaticVoidSignature(
            context, context.GetWellKnownType(WellKnownType.Int64), type,
            context.GetWellKnownType(WellKnownType.Int32).MakeByRefType());

        Assert.Equal(expectedSignature, WasmLowering.GetSignature(signature, WasmLowering.LoweringFlags.None).SignatureString);
        Assert.Equal(expectedOffsets, GetArgumentOffsets(context, signature));
    }

    /// <summary>
    /// The legacy <see cref="decimal"/> is also 16 bytes but only 8-byte aligned and not intrinsic,
    /// so it must keep the by-reference struct ABI rather than being split.
    /// </summary>
    [Fact]
    public void LegacyDecimalStaysByReference()
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        DefType type = (DefType)context.SystemModule.GetType("System"u8, "Decimal"u8);

        Assert.Equal(16, type.InstanceFieldSize.AsInt);
        Assert.Equal(8, type.InstanceFieldAlignment.AsInt);
        Assert.False(WasmLowering.TryGetMultiSegmentLayout(type, out _, out _));

        MethodSignature signature = MakeStaticVoidSignature(
            context, context.GetWellKnownType(WellKnownType.Int64), type,
            context.GetWellKnownType(WellKnownType.Int32).MakeByRefType());

        Assert.Equal("vlS16ip", WasmLowering.GetSignature(signature, WasmLowering.LoweringFlags.None).SignatureString);
    }

    /// <summary>
    /// An elevated encoding records layout, not identity, so raising resolves one stand-in for
    /// every type that spells it. That is sound only while the stand-in has the same size and
    /// alignment, since the thunk's frame layout is derived from the raised signature, and only
    /// while the stand-in lowers back to the encoding it came from -- otherwise the two sides of
    /// a thunk would key it differently.
    /// </summary>
    [Theory]
    [InlineData(Int128Type)]
    [InlineData(UInt128Type)]
    [InlineData(Decimal128Type)]
    [InlineData(Vector256OfT)]
    [InlineData(Vector512OfT)]
    public void RaisingResolvesALayoutEquivalentStandIn(string typeName)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        DefType multiSlot = InstantiateMultiSlotType(context, typeName);

        WasmSignature lowered = WasmLowering.GetSignature(
            MakeStaticVoidSignature(context, multiSlot), WasmLowering.LoweringFlags.None);
        var raised = (DefType)WasmLowering.RaiseSignature(lowered, context)[0];

        Assert.Equal(multiSlot.InstanceFieldSize.AsInt, raised.InstanceFieldSize.AsInt);
        Assert.Equal(multiSlot.InstanceFieldAlignment.AsInt, raised.InstanceFieldAlignment.AsInt);
        Assert.Equal(
            lowered.SignatureString,
            WasmLowering.GetSignature(
                MakeStaticVoidSignature(context, raised), WasmLowering.LoweringFlags.None).SignatureString);
    }

    /// <summary>
    /// <see cref="System.Int128"/>, <see cref="System.UInt128"/> and
    /// <see cref="System.Numerics.Decimal128"/> are all 16 bytes, 16-byte aligned and two i64
    /// slots, so they share the <c>l2</c> encoding and a thunk built for one serves the others.
    /// Pinned here because that sharing is only sound while their frame layouts agree.
    /// </summary>
    [Fact]
    public void SixteenByteTwoSlotTypesShareAnEncodingAndALayout()
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();

        foreach (string typeName in new[] { Int128Type, UInt128Type, Decimal128Type })
        {
            MethodSignature signature = MakeStaticVoidSignature(
                context,
                context.GetWellKnownType(WellKnownType.Int64),
                InstantiateMultiSlotType(context, typeName),
                context.GetWellKnownType(WellKnownType.Int32).MakeByRefType());

            Assert.Equal(
                "vll2ip",
                WasmLowering.GetSignature(signature, WasmLowering.LoweringFlags.None).SignatureString);
            Assert.Equal(new[] { 0, 16, 32 }, GetArgumentOffsets(context, signature));
        }
    }


    /// <summary>
    /// A single-field struct is passed as the type it wraps, so one holding a <c>v128</c> encodes
    /// as <c>V</c> and lays out exactly like the vector itself, and one holding a multi-slot type
    /// splits into the same slots. Adding a second field takes that away: the struct is then an
    /// ordinary aggregate and keeps the by-reference ABI at its own size.
    /// </summary>
    [Theory]
    [InlineData(Vector128OfT, "vlVip")]
    [InlineData(Vector256OfT, "vlV2ip")]
    [InlineData(Vector512OfT, "vlV4ip")]
    public void SingleFieldStructIsPassedAsTheTypeItWraps(string typeName, string expectedSignature)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        DefType wrapped = InstantiateVector(context, typeName, WellKnownType.Int32);
        DefType wrapper = MakeValueTuple(context, wrapped);

        Assert.Equal(wrapped.InstanceFieldSize.AsInt, wrapper.InstanceFieldSize.AsInt);
        Assert.Equal(expectedSignature, SignatureOf(context, wrapped));
        Assert.Equal(expectedSignature, SignatureOf(context, wrapper));
        Assert.Equal(OffsetsOf(context, wrapped), OffsetsOf(context, wrapper));

        // A second field makes it an ordinary aggregate, so it goes back to the struct ABI.
        DefType twoFields = MakeValueTuple(context, wrapped, wrapped);
        Assert.Equal($"vlS{twoFields.InstanceFieldSize.AsInt}ip", SignatureOf(context, twoFields));
    }

    /// <summary>
    /// The wrapper rule is the same for <see cref="System.Int128"/>, which is what lets a struct
    /// holding one keep the slot form rather than falling back to <c>S&lt;N&gt;</c>.
    /// </summary>
    [Fact]
    public void SingleFieldStructWrappingAMultiSlotScalarKeepsItsSlots()
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        DefType int128 = (DefType)context.SystemModule.GetType("System"u8, "Int128"u8);
        DefType wrapper = MakeValueTuple(context, int128);

        Assert.Equal("vll2ip", SignatureOf(context, wrapper));
        Assert.Equal(OffsetsOf(context, int128), OffsetsOf(context, wrapper));
    }

    private static DefType MakeValueTuple(ReadyToRunCompilerContext context, params TypeDesc[] fields) =>
        ((MetadataType)context.SystemModule.GetType(
            "System"u8, System.Text.Encoding.UTF8.GetBytes($"ValueTuple`{fields.Length}")))
                .MakeInstantiatedType(new Instantiation(fields));

    /// <summary>
    /// Lowers <c>static void M(long, T, ref int)</c>, the shape these tests use to show where an
    /// argument lands relative to neighbours that pin the alignment either side of it.
    /// </summary>
    private static string SignatureOf(ReadyToRunCompilerContext context, TypeDesc type) =>
        WasmLowering.GetSignature(MakeProbeSignature(context, type), WasmLowering.LoweringFlags.None).SignatureString;

    private static List<int> OffsetsOf(ReadyToRunCompilerContext context, TypeDesc type) =>
        GetArgumentOffsets(context, MakeProbeSignature(context, type));

    private static MethodSignature MakeProbeSignature(ReadyToRunCompilerContext context, TypeDesc type) =>
        MakeStaticVoidSignature(
            context,
            context.GetWellKnownType(WellKnownType.Int64),
            type,
            context.GetWellKnownType(WellKnownType.Int32).MakeByRefType());


    /// <summary>
    /// The generator encodes a type in parameter position with a single token. These are the three
    /// shapes that encoding exists to tell apart: a multi-field struct, which goes by reference and
    /// carries its size; a single-field wrapper, which is passed as the field it wraps; and a
    /// primitive.
    /// </summary>
    [Theory]
    [InlineData("Guid", "S16")]
    [InlineData("DateTime", "l")]
    [InlineData("Int32", "i")]
    public void PortableCallHelpersGeneratorEncodesTypesTheWayTheCompilerLowersThem(string typeName, string expected)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();

        Assert.Equal(expected, InteropSignature.GetAbiToken(GetSystemType(context, typeName)));
    }

    /// <summary>
    /// A struct that holds a reference lays out through the auto-layout path, which asks the
    /// compilation group whether the base offset needs aligning. Generation is not a compilation, so
    /// it has to configure a group itself for that question to have an answer at all.
    /// </summary>
    [Fact]
    public void PortableCallHelpersGeneratorComputesLayoutOfStructsHoldingReferences()
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        var type = GetSystemType(context, "RuntimeTypeHandle");

        // If this stops holding, the test no longer covers the auto-layout path it was written for.
        Assert.True(type.ContainsGCPointers, $"{type} was chosen because it holds a reference");

        // One field the size of the whole struct: lowered to that field, a reference, passed as i32.
        Assert.Equal("i", InteropSignature.GetAbiToken(type));
    }

    /// <summary>
    /// The thunk a method gets is keyed by its lowered signature, so the generator has to encode a
    /// method exactly as the compiler lowers it. Anything else and the interpreter calls through a
    /// thunk built for a different shape.
    /// </summary>
    [Fact]
    public void PortableCallHelpersGeneratorEncodesMethodsLikeTheCompiler()
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        var method = (EcmaMethod)GetSystemType(context, "DateTime").GetMethod("AddTicks"u8, null);

        string expected = WasmLowering.GetSignature(method.Signature, WasmLowering.LoweringFlags.None).SignatureString;
        _output.WriteLine($"{method} lowers to '{expected}'");

        Assert.Equal(expected, InteropSignature.GetMethodSignature(method));
    }

    /// <summary>
    /// A type has to get the same token at the interop boundary as it does inside a lowered method
    /// signature, because the runtime looks a thunk up by the signature the compiler produced. The
    /// two encoders are separate code, so this pins them together for each shape the ABI treats
    /// differently: multi-segment types passed by value across several slots, structs passed by
    /// reference, single-field wrappers, and primitives.
    /// </summary>
    [Theory]
    [InlineData("Int128")]
    [InlineData("UInt128")]
    [InlineData("Guid")]
    [InlineData("DateTime")]
    [InlineData("Int32")]
    [InlineData("Double")]
    public void PortableCallHelpersGeneratorEncodesTypesTheSameWayInAndOutOfASignature(string typeName)
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        TypeDesc type = GetSystemType(context, typeName);

        string signature = WasmLowering.GetSignature(
            MakeStaticVoidSignature(context, type),
            WasmLowering.LoweringFlags.None).SignatureString;
        _output.WriteLine($"{typeName} lowers to '{signature}' in a signature");

        // 'v' return, then the single parameter, then the 'p' entrypoint suffix.
        List<string> tokens = InteropSignature.ParseSignatureTokens(signature);
        Assert.Equal(tokens[1], InteropSignature.GetAbiToken(type));
    }

    [Theory]
    [InlineData("int", "System.Int128", "l2")]
    [InlineData("System.Int128", "int", "l2")]
    [InlineData("int", "System.Runtime.Intrinsics.Vector128<int>", "V")]
    [InlineData("System.Runtime.Intrinsics.Vector128<int>", "int", "V")]
    public void PortableCallHelpersGeneratorRejectsUnsupportedSignatureTokens(
        string returnType, string parameterType, string expectedToken)
    {
        string source = $$"""
            using System;
            using System.Runtime.InteropServices;

            public static class Exports
            {
                [UnmanagedCallersOnly(EntryPoint = "callback")]
                public static {{returnType}} Handle({{parameterType}} value) => default;
            }
            """;

        AssertPortableCallHelpersGeneratorRejects(source, $"has unsupported signature token '{expectedToken}'");
    }

    private void AssertPortableCallHelpersGeneratorRejects(string source, string expectedError)
    {
        string workingDirectory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(workingDirectory);

        try
        {
            string inputAssembly = CompileCallbackAssembly(source, Path.Combine(workingDirectory, "Callbacks.dll"));
            var options = new PortableCallHelpersGeneratorOptions
            {
                OutputDirectory = Path.Combine(workingDirectory, "generated"),
                TargetOS = "browser",
                PInvokeModules = new[] { "libSystem.Native" },
            };

            var log = new StringWriter();
            int exitCode = PortableCallHelpersGenerator.Run(
                WasmTestHelpers.CreateContext(inputAssembly), options, new Logger(log, isVerbose: false));

            Assert.Equal(1, exitCode);
            Assert.Contains(expectedError, log.ToString());
        }
        finally
        {
            // The type system maps an input assembly with FileShare.Read and never releases it - the
            // context is not disposable - so on Windows the compiled input cannot be deleted while
            // this process lives. Cleaning up is best effort rather than a second way to fail.
            try
            {
                Directory.Delete(workingDirectory, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// An exported callback resolves its MethodDesc at run time through
    /// LookupUnmanagedCallersOnlyMethodByName, which matches on the declaring type and the method name
    /// alone. Overloads are indistinguishable to it, so generation has to reject a name it could not
    /// resolve rather than emit a wrapper that calls whichever one the walk reaches first.
    /// </summary>
    [Theory]
    // Two exported overloads: the lookup cannot tell them apart.
    [InlineData("[UnmanagedCallersOnly(EntryPoint = \"cb_one\")]", "Handle",
                "[UnmanagedCallersOnly(EntryPoint = \"cb_two\")]", "Handle", true)]
    // The twin does not have to be exported to be returned by the walk, which only tests the attribute.
    [InlineData("[UnmanagedCallersOnly(EntryPoint = \"cb_one\")]", "Handle",
                "[UnmanagedCallersOnly]", "Handle", true)]
    // Distinct names resolve unambiguously.
    [InlineData("[UnmanagedCallersOnly(EntryPoint = \"cb_one\")]", "HandleOne",
                "[UnmanagedCallersOnly(EntryPoint = \"cb_two\")]", "HandleTwo", false)]
    // Nothing is exported, so neither wrapper reaches the name lookup: the runtime hands both their
    // MethodDesc through the arity-aware g_ReverseThunks key instead.
    [InlineData("[UnmanagedCallersOnly]", "Handle", "[UnmanagedCallersOnly]", "Handle", false)]
    public void PortableCallHelpersGeneratorRejectsAnExportItCouldNotResolveByName(
        string firstAttribute, string firstName, string secondAttribute, string secondName, bool expectRejected)
    {
        string source = $$"""
            using System.Runtime.InteropServices;

            public static class Exports
            {
                {{firstAttribute}}
                public static int {{firstName}}(int a) => a;

                {{secondAttribute}}
                public static int {{secondName}}(int a, int b) => a + b;
            }
            """;

        string workingDirectory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(workingDirectory);

        try
        {
            string inputAssembly = CompileCallbackAssembly(source, Path.Combine(workingDirectory, "Callbacks.dll"));
            string outputDirectory = Path.Combine(workingDirectory, "generated");

            var options = new PortableCallHelpersGeneratorOptions
            {
                OutputDirectory = outputDirectory,
                TargetOS = "browser",
                PInvokeModules = new[] { "libSystem.Native" },
            };

            var log = new StringWriter();
            int exitCode = PortableCallHelpersGenerator.Run(
                WasmTestHelpers.CreateContext(inputAssembly), options, new Logger(log, isVerbose: false));

            if (expectRejected)
            {
                Assert.Equal(1, exitCode);
                Assert.Contains($"declares more than one [UnmanagedCallersOnly] method named '{firstName}'", log.ToString());
            }
            else
            {
                Assert.Equal(0, exitCode);
                Assert.DoesNotContain("declares more than one", log.ToString());
            }
        }
        finally
        {
            // The type system maps an input assembly with FileShare.Read and never releases it - the
            // context is not disposable - so on Windows the compiled input cannot be deleted while
            // this process lives. Cleaning up is best effort rather than a second way to fail.
            try
            {
                Directory.Delete(workingDirectory, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// The interpreter looks up a thunk for each unmanaged <c>calli</c> by signature, so the generator
    /// has to emit one for every function pointer signature an app calls through, whatever the
    /// calling convention spelling.
    /// </summary>
    [Fact]
    public void PortableCallHelpersGeneratorEmitsThunksForUnmanagedCalliSites()
    {
        string source = """
            public struct FloatPair
            {
                public float X;
                public float Y;
            }

            public static unsafe class Calls
            {
                public static FloatPair MemberFunction(delegate* unmanaged[Cdecl, MemberFunction]<void*, long, FloatPair> fn)
                    => fn(null, 1);

                public static int ThisCall(delegate* unmanaged[Thiscall]<void*, double, double, double, int> fn)
                    => fn(null, 1, 2, 3);

                public static double Managed(delegate*<int, int, int, int, int, int, double> fn)
                    => fn(1, 2, 3, 4, 5, 6);

                public static T Generic<T>(delegate* unmanaged<T> fn)
                    => fn();
            }
            """;

        string workingDirectory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(workingDirectory);

        try
        {
            string inputAssembly = CompileCallbackAssembly(source, Path.Combine(workingDirectory, "Calls.dll"), allowUnsafe: true);
            string outputDirectory = Path.Combine(workingDirectory, "generated");

            var options = new PortableCallHelpersGeneratorOptions
            {
                OutputDirectory = outputDirectory,
                TargetOS = "browser",
                PInvokeModules = new[] { "libSystem.Native" },
            };

            var log = new StringWriter();
            int exitCode = PortableCallHelpersGenerator.Run(
                WasmTestHelpers.CreateContext(inputAssembly), options, new Logger(log, isVerbose: true));

            Assert.True(exitCode == 0, log.ToString());

            WasmObjectSymbols thunks = ReadWasmObjectSymbols(File.ReadAllBytes(
                Path.Combine(outputDirectory, PortableCallHelpersGenerator.CallHelpersObjectFileName)));
            Assert.Contains("MS8il", thunks.Strings);
            Assert.Contains("Miiddd", thunks.Strings);
            Assert.DoesNotContain("Mdiiiiii", thunks.Strings);
        }
        finally
        {
            try
            {
                Directory.Delete(workingDirectory, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// Native code calls a reverse thunk with the wasm C ABI, which returns a struct it cannot pass as a
    /// single scalar through a hidden leading pointer instead of a return value. The thunk has to take
    /// that pointer and hand it to the interpreter as the return buffer, or the indirect call from
    /// native code traps with a signature mismatch.
    /// </summary>
    [Fact]
    public void PortableCallHelpersGeneratorReturnsStructsThroughHiddenPointerInReverseThunks()
    {
        string source = """
            using System.Runtime.InteropServices;

            public struct FloatPair
            {
                public float X;
                public float Y;
            }

            public struct Width
            {
                public float Value;
            }

            public static class Callbacks
            {
                [UnmanagedCallersOnly]
                public static FloatPair GetPair(nint self, int unused) => default;

                [UnmanagedCallersOnly]
                public static Width GetWidth(nint self) => default;

                [UnmanagedCallersOnly(EntryPoint = "export_pair")]
                public static FloatPair ExportPair(int value) => default;
            }
            """;

        string workingDirectory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(workingDirectory);

        try
        {
            string inputAssembly = CompileCallbackAssembly(source, Path.Combine(workingDirectory, "Callbacks.dll"));
            string outputDirectory = Path.Combine(workingDirectory, "generated");

            var options = new PortableCallHelpersGeneratorOptions
            {
                OutputDirectory = outputDirectory,
                TargetOS = "browser",
                PInvokeModules = new[] { "libSystem.Native" },
            };

            var log = new StringWriter();
            int exitCode = PortableCallHelpersGenerator.Run(
                WasmTestHelpers.CreateContext(inputAssembly), options, new Logger(log, isVerbose: false));

            Assert.True(exitCode == 0, log.ToString());

            WasmObjectSymbols reverse = ReadWasmObjectSymbols(File.ReadAllBytes(
                Path.Combine(outputDirectory, PortableCallHelpersGenerator.CallHelpersObjectFileName)));
            Assert.Equal(Signature([I32, I32, I32], []), reverse.DefinedFunctions["__callhelpers_reverse_Call_Callbacks__Callbacks_GetPair_I32_I32_RetS8"]);
            Assert.Equal(Signature([I32], [F32]), reverse.DefinedFunctions["__callhelpers_reverse_Call_Callbacks__Callbacks_GetWidth_I32_RetF32"]);
            Assert.Equal(Signature([I32, I32], []), reverse.DefinedFunctions["__callhelpers_reverse_Call_Callbacks__Callbacks_ExportPair_I32_RetS8"]);
            Assert.Equal(Signature([I32, I32], []), reverse.DefinedFunctions["export_pair"]);
        }
        finally
        {
            try
            {
                Directory.Delete(workingDirectory, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// The generated wrapper only needs to reach the R2R native entrypoint for callbacks exported by
    /// name: native code calls the extern "C" export (and thus the wrapper) directly. Every other
    /// reverse thunk is handed out by the runtime, which already prefers R2R code before falling back to
    /// the interpreter wrapper, so the dispatch is emitted for exports alone. Every wrapper still calls
    /// the native code the runtime reports when the method switches to it after the wrapper was handed out.
    /// </summary>
    /// <summary>
    /// The interpreter reads a struct argument by value from its slot, and a narrow result from the low
    /// bytes of the buffer it returns into. The reverse thunk has to copy the struct the native caller
    /// passes a pointer to, and zero the result buffer before the interpreter writes into it.
    /// </summary>
    [Fact]
    public void PortableCallHelpersGeneratorSpillsReverseThunkArgumentsAsTheInterpreterReadsThem()
    {
        string source = """
            using System.Runtime.InteropServices;

            public struct Pair
            {
                public long A;
                public long B;
            }

            public struct Narrow
            {
                public byte Value;
            }

            public static class Callbacks
            {
                [UnmanagedCallersOnly]
                public static Narrow Take(int first, Pair pair) => default;
            }
            """;

        string workingDirectory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(workingDirectory);

        try
        {
            string inputAssembly = CompileCallbackAssembly(source, Path.Combine(workingDirectory, "Callbacks.dll"));
            string outputDirectory = Path.Combine(workingDirectory, "generated");

            var options = new PortableCallHelpersGeneratorOptions
            {
                OutputDirectory = outputDirectory,
                TargetOS = "browser",
                PInvokeModules = new[] { "libSystem.Native" },
            };

            var log = new StringWriter();
            int exitCode = PortableCallHelpersGenerator.Run(
                WasmTestHelpers.CreateContext(inputAssembly), options, new Logger(log, isVerbose: false));

            Assert.True(exitCode == 0, log.ToString());

            WasmObjectSymbols reverse = ReadWasmObjectSymbols(File.ReadAllBytes(
                Path.Combine(outputDirectory, PortableCallHelpersGenerator.CallHelpersObjectFileName)));
            KeyValuePair<string, string> thunk = Assert.Single(reverse.DefinedFunctions,
                function => function.Key.StartsWith("__callhelpers_reverse_Call_Callbacks__Callbacks_Take_", StringComparison.Ordinal));
            Assert.Equal(Signature([I32, I32], [I32]), thunk.Value);

            byte[] body = reverse.FunctionBodies[thunk.Key];
            Assert.True(body.AsSpan().IndexOf((ReadOnlySpan<byte>)[0xFC, 0x0A, 0x00, 0x00]) >= 0, "The struct argument is not copied into its slot.");
            Assert.True(body.AsSpan().IndexOf((ReadOnlySpan<byte>)[0x42, 0x00, 0x37]) >= 0, "The result buffer is not zeroed.");
        }
        finally
        {
            try
            {
                Directory.Delete(workingDirectory, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    [Theory]
    [InlineData("[UnmanagedCallersOnly(EntryPoint = \"cb_export\")]", true)]
    [InlineData("[UnmanagedCallersOnly]", false)]
    public void PortableCallHelpersGeneratorEmitsR2RDispatchForExportsOnly(string attribute, bool expectR2RDispatch)
    {
        string source = $$"""
            using System.Runtime.InteropServices;

            public static class Exports
            {
                {{attribute}}
                public static int Handle(int value) => value;
            }
            """;

        string workingDirectory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(workingDirectory);

        try
        {
            string inputAssembly = CompileCallbackAssembly(source, Path.Combine(workingDirectory, "Callbacks.dll"));
            string outputDirectory = Path.Combine(workingDirectory, "generated");

            var options = new PortableCallHelpersGeneratorOptions
            {
                OutputDirectory = outputDirectory,
                TargetOS = "browser",
                PInvokeModules = new[] { "libSystem.Native" },
            };

            var log = new StringWriter();
            int exitCode = PortableCallHelpersGenerator.Run(
                WasmTestHelpers.CreateContext(inputAssembly), options, new Logger(log, isVerbose: false));

            Assert.Equal(0, exitCode);
            WasmObjectSymbols reverse = ReadWasmObjectSymbols(File.ReadAllBytes(
                Path.Combine(outputDirectory, PortableCallHelpersGenerator.CallHelpersObjectFileName)));

            // CoreLib is part of the scan context, so its own exported callbacks emit R2R dispatch too.
            // Scope the assertions to this callback's symbols to test the gating in isolation.
            const string symbol = "Callbacks__Exports_Handle_I32_RetI32";
            Assert.Equal(Signature([I32], [I32]), reverse.DefinedFunctions["__callhelpers_reverse_Call_" + symbol]);
            Assert.Equal(expectR2RDispatch, reverse.DefinedFunctions.ContainsKey("cb_export"));

            // An export's wrapper state caches the R2R entrypoint after the MethodDesc.
            Assert.Equal(expectR2RDispatch ? 8 : 4, reverse.DefinedData["__callhelpers_reverse_state_" + symbol]);
        }
        finally
        {
            try
            {
                Directory.Delete(workingDirectory, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    [Theory]
    [InlineData("browser")]
    [InlineData("wasi")]
    public void PortableCallHelpersGeneratorEmitsCoreLibQCalls(string targetOS)
    {
        string source = """
            using System;
            using System.Runtime.CompilerServices;
            using System.Runtime.InteropServices;
            using System.Runtime.Versioning;

            [assembly: DisableRuntimeMarshalling]

            public static class Imports
            {
                [DllImport("Native", EntryPoint = "Native_Test")]
                public static extern int Native();
                [DllImport("QCall", EntryPoint = "QCall_Test")]
                public static extern long First(int value, ref long result);
                [DllImport("QCall", EntryPoint = "QCall_Test")]
                public static extern long Second(int value, ref long result);
                [DllImport("QCall")]
                public static extern IntPtr memmove(IntPtr dest, IntPtr src, UIntPtr length);
                [DllImport("QCall")]
                public static extern IntPtr memset(IntPtr dest, int value, UIntPtr length);
                [UnsupportedOSPlatform("browser"), UnsupportedOSPlatform("wasi")]
                [DllImport("QCall", EntryPoint = "QCall_Unavailable")]
                public static extern void Unavailable();
            }

            namespace System
            {
                public class Object { }
                public class ValueType { }
                public class Enum : ValueType { }
                public struct Void { }
                public struct Boolean { }
                public struct Byte { }
                public struct Int16 { }
                public struct Int32 { }
                public struct Int64 { }
                public struct UInt16 { }
                public struct UInt32 { }
                public struct UInt64 { }
                public struct Single { }
                public struct Double { }
                public struct Char { }
                public struct SByte { }
                public struct IntPtr { }
                public struct UIntPtr { }
                public sealed class String { }
                public class Attribute { }
                public enum AttributeTargets { All = 32767 }
                public sealed class AttributeUsageAttribute : Attribute
                {
                    public AttributeUsageAttribute(AttributeTargets targets) { }
                    public bool AllowMultiple { get; set; }
                    public bool Inherited { get; set; }
                }
            }
            namespace System.Runtime.CompilerServices
            {
                public sealed class DisableRuntimeMarshallingAttribute : System.Attribute { }
            }
            namespace System.Runtime.InteropServices
            {
                public sealed class DllImportAttribute : System.Attribute
                {
                    public DllImportAttribute(string library) { }
                    public string EntryPoint;
                }
            }
            namespace System.Runtime.Versioning
            {
                [System.AttributeUsage(System.AttributeTargets.All, AllowMultiple = true)]
                public sealed class UnsupportedOSPlatformAttribute : System.Attribute
                {
                    public UnsupportedOSPlatformAttribute(string platform) { }
                }
            }
            """;
        string workingDirectory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(workingDirectory);

        try
        {
            string inputAssembly = CompileCallbackAssembly(source,
                Path.Combine(workingDirectory, CoreLibSimpleName + ".dll"), useCoreLibReference: false);
            ReadyToRunCompilerContext context = WasmTestHelpers.CreateContextWithCoreLib(
                targetOS == "browser" ? TargetOS.Browser : TargetOS.Wasi, inputAssembly);

            var options = new PortableCallHelpersGeneratorOptions
            {
                OutputDirectory = Path.Combine(workingDirectory, "generated"),
                TargetOS = targetOS,
                PInvokeModules = new[] { "Native", "QCall" },
            };

            var log = new StringWriter();
            int exitCode = PortableCallHelpersGenerator.Run(context, options, new Logger(log, isVerbose: false));
            Assert.True(exitCode == 0, log.ToString());

            string objectPath = Path.Combine(options.OutputDirectory, PortableCallHelpersGenerator.CallHelpersObjectFileName);
            byte[] pinvokeObject = File.ReadAllBytes(objectPath);
            WasmObjectSymbols table = ReadWasmObjectSymbols(pinvokeObject);
            Assert.Contains("_Z30ResolveRuntimeHelperEntrypointPKc", table.DefinedFunctions.Keys);
            Assert.Equal(Signature([], [I32]), table.ImportedFunctions["Native_Test"]);
            Assert.Contains("Native", table.Strings);
            Assert.DoesNotContain("QCall", table.Strings);
            Assert.DoesNotContain("QCall_Unavailable", table.Strings);
            Assert.DoesNotContain("QCall_Unavailable", table.ImportedFunctions.Keys);

            // QCall_Test, memmove and memset, one { name, function } entry each.
            Assert.Equal(3 * 8, table.DefinedData["__callhelpers_qcalls"]);
            Assert.Equal(Signature([I32, I32], [I64]), table.ImportedFunctions["QCall_Test"]);
            Assert.Single(table.Strings, name => name == "QCall_Test");
            Assert.Contains("memmove", table.Strings);
            Assert.Contains("memset", table.Strings);
            string memoryPrefix = targetOS == "browser" ? "QCall_" : "";
            Assert.Equal(Signature([I32, I32, I32], [I32]), table.ImportedFunctions[memoryPrefix + "memmove"]);
            Assert.Equal(Signature([I32, I32, I32], [I32]), table.ImportedFunctions[memoryPrefix + "memset"]);
            Assert.DoesNotContain(targetOS == "browser" ? "memmove" : "QCall_memmove", table.ImportedFunctions.Keys);
            Assert.DoesNotContain(targetOS == "browser" ? "memset" : "QCall_memset", table.ImportedFunctions.Keys);

            int repeatExitCode = PortableCallHelpersGenerator.Run(context, options, new Logger(log, isVerbose: false));
            Assert.True(repeatExitCode == 0, log.ToString());
            Assert.Equal(pinvokeObject, File.ReadAllBytes(objectPath));
        }
        finally
        {
            try
            {
                Directory.Delete(workingDirectory, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    [Theory]
    [InlineData("browser")]
    [InlineData("wasi")]
    public void PortableCallHelpersGeneratorIgnoresNonCoreLibQCalls(string targetOS)
    {
        string source = """
            using System.Runtime.CompilerServices;
            using System.Runtime.InteropServices;

            [assembly: DisableRuntimeMarshalling]

            public static class Imports
            {
                [DllImport("Native", EntryPoint = "Native_Test")]
                public static extern int Native();
                [DllImport("QCall", EntryPoint = "QCall_NonCoreLib")]
                public static extern int QCall();
            }
            """;
        string workingDirectory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(workingDirectory);

        try
        {
            string inputAssembly = CompileCallbackAssembly(source, Path.Combine(workingDirectory, "Imports.dll"));
            ReadyToRunCompilerContext context = WasmTestHelpers.CreateContextWithCoreLib(
                targetOS == "browser" ? TargetOS.Browser : TargetOS.Wasi, TestPaths.SystemPrivateCoreLibPath, inputAssembly);
            context.InputFilePaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "Imports", inputAssembly },
            };
            context.ReferenceFilePaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { CoreLibSimpleName, TestPaths.SystemPrivateCoreLibPath },
            };

            var options = new PortableCallHelpersGeneratorOptions
            {
                OutputDirectory = Path.Combine(workingDirectory, "generated"),
                TargetOS = targetOS,
                PInvokeModules = new[] { "Native", "QCall" },
            };

            var log = new StringWriter();
            int exitCode = PortableCallHelpersGenerator.Run(context, options, new Logger(log, isVerbose: false));
            Assert.True(exitCode == 0, log.ToString());

            WasmObjectSymbols table = ReadWasmObjectSymbols(File.ReadAllBytes(
                Path.Combine(options.OutputDirectory, PortableCallHelpersGenerator.CallHelpersObjectFileName)));
            Assert.Contains("Native_Test", table.ImportedFunctions.Keys);
            Assert.Contains("_Z30ResolveRuntimeHelperEntrypointPKc", table.DefinedFunctions.Keys);
            Assert.DoesNotContain("__callhelpers_qcalls", table.DefinedData.Keys);
            Assert.DoesNotContain("QCall_NonCoreLib", table.Strings);
            Assert.DoesNotContain("QCall_NonCoreLib", table.ImportedFunctions.Keys);
            Assert.DoesNotContain("QCall", table.Strings);
        }
        finally
        {
            try
            {
                Directory.Delete(workingDirectory, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    [Fact]
    public void PortableCallHelpersWasmImportsUseModuleAndEntryPoint()
    {
        string workingDirectory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(workingDirectory);
        try
        {
            string input = CompileCallbackAssembly("""
                using System.Runtime.CompilerServices;
                using System.Runtime.InteropServices;
                [assembly: DisableRuntimeMarshalling]
                public static class Imports
                {
                    [DllImport("module-a", EntryPoint = "shared"), WasmImportLinkage]
                    public static extern int First(int value);
                    [DllImport("module-a", EntryPoint = "shared"), WasmImportLinkage]
                    public static extern int Duplicate(int value);
                    [DllImport("module-b", EntryPoint = "shared"), WasmImportLinkage]
                    public static extern double Second(double value);
                    [DllImport("module-c", EntryPoint = "incompatible"), WasmImportLinkage]
                    public static extern int IncompatibleFirst(int value);
                    [DllImport("module-c", EntryPoint = "incompatible"), WasmImportLinkage]
                    public static extern double IncompatibleSecond(double value);
                    [DllImport("Native", EntryPoint = "static_function")]
                    public static extern int Static(int value);
                }
                """, Path.Combine(workingDirectory, "Imports.dll"));
            ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext(input);
            var options = new PortableCallHelpersGeneratorOptions
            {
                OutputDirectory = Path.Combine(workingDirectory, "generated"),
                TargetOS = "browser",
                PInvokeModules = ["Native"],
            };
            var log = new StringWriter();
            Assert.True(PortableCallHelpersGenerator.Run(context, options, new Logger(log, isVerbose: false)) == 0,
                log.ToString());
            Assert.Contains("WASM0001", log.ToString());
            string objectPath = Path.Combine(options.OutputDirectory, PortableCallHelpersGenerator.CallHelpersObjectFileName);
            byte[] callHelpersObject = ReadCallHelpersObject(options.OutputDirectory);
            DateTime timestamp = File.GetLastWriteTimeUtc(objectPath);
            WasmObjectSymbols symbols = ReadWasmObjectSymbols(callHelpersObject);
            Assert.Equal(Signature([I32], [I32]), symbols.ImportedFunctions["static_function"]);
            Assert.Contains("static_function", symbols.Strings);

            // The imported modules are named once, by the import table, and not by the static P/Invoke tables.
            Assert.Single(symbols.Strings, name => name == "module-a");
            Assert.Single(symbols.Strings, name => name == "module-b");

            Dictionary<string, byte[]> sections = ReadWasmObjectSections(callHelpersObject);
            using var types = new BinaryReader(new MemoryStream(sections[nameof(WasmSectionType.Type)]));
            var signatures = new List<(byte[] Parameters, byte[] Returns)>();
            int typeCount = types.Read7BitEncodedInt();
            for (int i = 0; i < typeCount; i++)
            {
                Assert.Equal(FuncType, types.ReadByte());
                byte[] parameters = types.ReadBytes(types.Read7BitEncodedInt());
                byte[] returns = types.ReadBytes(types.Read7BitEncodedInt());
                signatures.Add((parameters, returns));
            }

            List<(string Module, string Name, int Type)> functions = ReadWasmFunctionImports(sections[nameof(WasmSectionType.Import)]);

            // Every other import is a linker symbol from the default "env" module.
            List<(string Module, string Name, int Type)> wasmImports = functions
                .Where(function => function.Module != "env")
                .OrderBy(function => function.Module, StringComparer.Ordinal)
                .ToList();
            Assert.Equal(2, wasmImports.Count);
            Assert.Equal(("module-a", "shared"), (wasmImports[0].Module, wasmImports[0].Name));
            Assert.Equal(("module-b", "shared"), (wasmImports[1].Module, wasmImports[1].Name));
            Assert.Equal([I32], signatures[wasmImports[0].Type].Parameters);
            Assert.Equal([I32], signatures[wasmImports[0].Type].Returns);
            Assert.Equal([F64], signatures[wasmImports[1].Type].Parameters);
            Assert.Equal([F64], signatures[wasmImports[1].Type].Returns);
            Assert.DoesNotContain(functions, function => function.Module == "env" && function.Name == "shared");

            List<WasmLinkingSymbol> linkingSymbols = ReadWasmLinkingSymbols(sections["linking"]);
            WasmLinkingSymbol table = Assert.Single(linkingSymbols, symbol => symbol.Name == "g_WasmPInvokeImports");
            List<(int Start, byte[] Bytes)> segments = ReadWasmDataSegments(sections[nameof(WasmSectionType.Data)]);
            (int segmentStart, byte[] segment) = segments[table.Segment];
            int tableStart = segmentStart + table.Offset;

            // Two records and the null terminator record, three pointers each.
            const int RecordSize = 12;
            Assert.All(segment.AsSpan(table.Offset + 2 * RecordSize, RecordSize).ToArray(), value => Assert.Equal(0, value));

            List<WasmRelocation> tableRelocations = ReadWasmRelocations(sections["reloc.DATA"])
                .Where(relocation => relocation.Offset >= tableStart && relocation.Offset < tableStart + 3 * RecordSize)
                .OrderBy(relocation => relocation.Offset)
                .ToList();
            Assert.Equal(6, tableRelocations.Count);
            var strings = new List<string>();
            for (int i = 0; i < tableRelocations.Count; i++)
            {
                WasmRelocation relocation = tableRelocations[i];
                Assert.Equal(i % 3 == 2 ? WasmRelocationType.TableIndexI32 : WasmRelocationType.MemoryAddrI32, relocation.Type);
                Assert.Equal(i * 4, relocation.Offset - tableStart);
                if (relocation.Type == WasmRelocationType.MemoryAddrI32)
                {
                    WasmLinkingSymbol target = linkingSymbols[relocation.Symbol];
                    Assert.Equal(WasmSymbolKind.Data, target.Kind);
                    byte[] stringSegment = segments[target.Segment].Bytes;
                    int start = target.Offset + relocation.Addend;
                    strings.Add(Encoding.UTF8.GetString(stringSegment, start, Array.IndexOf(stringSegment, (byte)0, start) - start));
                }
            }
            Assert.Equal(["module-a", "shared", "module-b", "shared"], strings);

            Assert.True(PortableCallHelpersGenerator.Run(context, options, new Logger(log, isVerbose: false)) == 0,
                log.ToString());
            Assert.Equal(callHelpersObject, File.ReadAllBytes(objectPath));
            Assert.Equal(timestamp, File.GetLastWriteTimeUtc(objectPath));
        }
        finally
        {
            try
            {
                Directory.Delete(workingDirectory, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// An entry of a wasm object's linking symbol table. For defined data symbols, <see cref="Segment"/> and
    /// <see cref="Offset"/> locate the symbol; otherwise they are -1.
    /// </summary>
    private sealed record WasmLinkingSymbol(WasmSymbolKind Kind, string? Name, int Segment, int Offset);

    private static List<WasmLinkingSymbol> ReadWasmLinkingSymbols(byte[] linkingSection)
    {
        var symbols = new List<WasmLinkingSymbol>();
        using var linking = new BinaryReader(new MemoryStream(linkingSection));
        Assert.Equal(2, linking.Read7BitEncodedInt());
        while (linking.BaseStream.Position < linking.BaseStream.Length)
        {
            var subsection = (WasmLinkingSubsection)linking.ReadByte();
            int size = linking.Read7BitEncodedInt();
            if (subsection != WasmLinkingSubsection.SymbolTable)
            {
                linking.BaseStream.Seek(size, SeekOrigin.Current);
                continue;
            }

            for (int count = linking.Read7BitEncodedInt(); count > 0; count--)
            {
                var kind = (WasmSymbolKind)linking.ReadByte();
                var flags = (WasmSymbolFlags)linking.Read7BitEncodedInt();
                bool undefined = flags.HasFlag(WasmSymbolFlags.Undefined), explicitName = flags.HasFlag(WasmSymbolFlags.ExplicitName);
                switch (kind)
                {
                    case WasmSymbolKind.Data:
                    {
                        string name = ReadWasmName(linking);
                        if (undefined)
                        {
                            symbols.Add(new WasmLinkingSymbol(kind, name, -1, -1));
                            break;
                        }

                        int segment = linking.Read7BitEncodedInt();
                        int offset = linking.Read7BitEncodedInt();
                        linking.Read7BitEncodedInt(); // size
                        symbols.Add(new WasmLinkingSymbol(kind, name, segment, offset));
                        break;
                    }
                    case WasmSymbolKind.Section:
                        linking.Read7BitEncodedInt();
                        symbols.Add(new WasmLinkingSymbol(kind, null, -1, -1));
                        break;
                    default:
                        linking.Read7BitEncodedInt();
                        symbols.Add(new WasmLinkingSymbol(kind, !undefined || explicitName ? ReadWasmName(linking) : null, -1, -1));
                        break;
                }
            }
        }
        return symbols;
    }

    private static string[] ReadWasmDataSegmentNames(byte[] linkingSection)
    {
        using var linking = new BinaryReader(new MemoryStream(linkingSection));
        Assert.Equal(2, linking.Read7BitEncodedInt());
        while (linking.BaseStream.Position < linking.BaseStream.Length)
        {
            var subsection = (WasmLinkingSubsection)linking.ReadByte();
            int size = linking.Read7BitEncodedInt();
            if (subsection != WasmLinkingSubsection.SegmentInfo)
            {
                linking.BaseStream.Seek(size, SeekOrigin.Current);
                continue;
            }

            string[] names = new string[linking.Read7BitEncodedInt()];
            for (int i = 0; i < names.Length; i++)
            {
                names[i] = ReadWasmName(linking);
                linking.Read7BitEncodedInt(); // alignment
                linking.Read7BitEncodedInt(); // flags
            }

            return names;
        }

        throw new InvalidDataException("Missing linking segment info subsection.");
    }

    // Returns each data segment's contents and the position of those contents within the data section, which is
    // what data relocation offsets are relative to.
    private static List<(int Start, byte[] Bytes)> ReadWasmDataSegments(byte[] dataSection)
    {
        var segments = new List<(int Start, byte[] Bytes)>();
        using var reader = new BinaryReader(new MemoryStream(dataSection));
        for (int count = reader.Read7BitEncodedInt(); count > 0; count--)
        {
            Assert.Equal(0, reader.Read7BitEncodedInt());
            Assert.Equal(0x41, reader.ReadByte()); // i32.const
            ReadSignedLeb(reader);
            Assert.Equal(0x0b, reader.ReadByte()); // end
            int size = reader.Read7BitEncodedInt();
            segments.Add((checked((int)reader.BaseStream.Position), reader.ReadBytes(size)));
        }
        return segments;
    }

    private sealed record WasmRelocation(WasmRelocationType Type, int Offset, int Symbol, int Addend);

    private static List<WasmRelocation> ReadWasmRelocations(byte[] relocationSection)
    {
        var relocations = new List<WasmRelocation>();
        using var reader = new BinaryReader(new MemoryStream(relocationSection));
        reader.Read7BitEncodedInt(); // target section index
        for (int count = reader.Read7BitEncodedInt(); count > 0; count--)
        {
            var type = (WasmRelocationType)reader.ReadByte();
            int offset = reader.Read7BitEncodedInt();
            int symbol = reader.Read7BitEncodedInt();
            int addend = type.HasAddend() ? ReadSignedLeb(reader) : 0;
            relocations.Add(new WasmRelocation(type, offset, symbol, addend));
        }
        Assert.Equal(reader.BaseStream.Length, reader.BaseStream.Position);
        return relocations;
    }

    private static int ReadSignedLeb(BinaryReader reader)
    {
        int result = 0, shift = 0;
        byte value;
        do
        {
            value = reader.ReadByte();
            result |= (value & 0x7f) << shift;
            shift += 7;
        }
        while ((value & 0x80) != 0);
        if (shift < 32 && (value & 0x40) != 0)
            result |= -1 << shift;
        return result;
    }

    private static Dictionary<string, byte[]> ReadWasmObjectSections(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes));
        Assert.Equal(new byte[] { 0, 0x61, 0x73, 0x6d, 1, 0, 0, 0 }, reader.ReadBytes(8));
        var sections = new Dictionary<string, byte[]>();
        while (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            var id = (WasmSectionType)reader.ReadByte();
            int size = reader.Read7BitEncodedInt();
            long end = reader.BaseStream.Position + size;
            string name = id == WasmSectionType.Custom ? ReadWasmName(reader) : id.ToString();
            sections.Add(name, reader.ReadBytes(checked((int)(end - reader.BaseStream.Position))));
        }
        return sections;
    }

    private static string ReadWasmName(BinaryReader reader)
        => Encoding.UTF8.GetString(reader.ReadBytes(reader.Read7BitEncodedInt()));

    private static void ReadLimits(BinaryReader reader)
    {
        int flags = reader.Read7BitEncodedInt();
        reader.Read7BitEncodedInt();
        if ((flags & 1) != 0)
            reader.Read7BitEncodedInt();
    }

    private const byte FuncType = 0x60;
    private const byte I32 = (byte)WasmValueType.I32, I64 = (byte)WasmValueType.I64, F32 = (byte)WasmValueType.F32, F64 = (byte)WasmValueType.F64;

    // Returns the module, name and type index of each imported function, in function index order.
    private static List<(string Module, string Name, int Type)> ReadWasmFunctionImports(byte[] importSection)
    {
        var functions = new List<(string Module, string Name, int Type)>();
        using var reader = new BinaryReader(new MemoryStream(importSection));
        for (int count = reader.Read7BitEncodedInt(); count > 0; count--)
        {
            string module = ReadWasmName(reader);
            string name = ReadWasmName(reader);
            switch ((WasmExternalKind)reader.ReadByte())
            {
                case WasmExternalKind.Function:
                    functions.Add((module, name, reader.Read7BitEncodedInt()));
                    break;
                case WasmExternalKind.Table:
                    reader.ReadByte(); // element type
                    ReadLimits(reader);
                    break;
                case WasmExternalKind.Memory:
                    ReadLimits(reader);
                    break;
                case WasmExternalKind.Global:
                    reader.ReadByte(); // value type
                    reader.ReadByte(); // mutability
                    break;
                case WasmExternalKind.Tag:
                    reader.ReadByte(); // attribute
                    reader.Read7BitEncodedInt(); // type index
                    break;
                default:
                    Assert.Fail("Unexpected import kind");
                    break;
            }
        }
        return functions;
    }

    private static string Signature(byte[] parameters, byte[] returns)
        => $"({Convert.ToHexString(parameters)})->({Convert.ToHexString(returns)})";

    /// <summary>
    /// The named symbols of a relocatable wasm object: function signatures (see <see cref="Signature"/>) and
    /// bodies, the sizes of the data it defines, and the NUL-terminated strings in its data segments.
    /// </summary>
    private sealed record WasmObjectSymbols(
        Dictionary<string, string> DefinedFunctions,
        Dictionary<string, byte[]> FunctionBodies,
        Dictionary<string, string> ImportedFunctions,
        Dictionary<string, int> DefinedData,
        List<string> Strings);

    private static WasmObjectSymbols ReadWasmObjectSymbols(byte[] bytes)
    {
        Dictionary<string, byte[]> sections = ReadWasmObjectSections(bytes);

        var types = new List<string>();
        if (sections.TryGetValue(nameof(WasmSectionType.Type), out byte[]? typeSection))
        {
            using var reader = new BinaryReader(new MemoryStream(typeSection));
            for (int count = reader.Read7BitEncodedInt(); count > 0; count--)
            {
                Assert.Equal(FuncType, reader.ReadByte());
                byte[] parameters = reader.ReadBytes(reader.Read7BitEncodedInt());
                types.Add(Signature(parameters, reader.ReadBytes(reader.Read7BitEncodedInt())));
            }
        }

        // Function index space: imports first, then definitions.
        var functions = new List<(string? ImportName, string Type)>();
        if (sections.TryGetValue(nameof(WasmSectionType.Import), out byte[]? importSection))
        {
            foreach ((_, string name, int type) in ReadWasmFunctionImports(importSection))
                functions.Add((name, types[type]));
        }
        int importedFunctionCount = functions.Count;
        if (sections.TryGetValue(nameof(WasmSectionType.Function), out byte[]? functionSection))
        {
            using var reader = new BinaryReader(new MemoryStream(functionSection));
            for (int count = reader.Read7BitEncodedInt(); count > 0; count--)
                functions.Add((null, types[reader.Read7BitEncodedInt()]));
        }

        var bodies = new List<byte[]>();
        if (sections.TryGetValue(nameof(WasmSectionType.Code), out byte[]? codeSection))
        {
            using var reader = new BinaryReader(new MemoryStream(codeSection));
            for (int count = reader.Read7BitEncodedInt(); count > 0; count--)
                bodies.Add(reader.ReadBytes(reader.Read7BitEncodedInt()));
        }

        var result = new WasmObjectSymbols([], [], [], [], []);
        using (var linking = new BinaryReader(new MemoryStream(sections["linking"])))
        {
            Assert.Equal(2, linking.Read7BitEncodedInt());
            while (linking.BaseStream.Position < linking.BaseStream.Length)
            {
                var subsection = (WasmLinkingSubsection)linking.ReadByte();
                int size = linking.Read7BitEncodedInt();
                if (subsection != WasmLinkingSubsection.SymbolTable)
                {
                    linking.BaseStream.Seek(size, SeekOrigin.Current);
                    continue;
                }

                for (int count = linking.Read7BitEncodedInt(); count > 0; count--)
                {
                    var kind = (WasmSymbolKind)linking.ReadByte();
                    var flags = (WasmSymbolFlags)linking.Read7BitEncodedInt();
                    bool undefined = flags.HasFlag(WasmSymbolFlags.Undefined), explicitName = flags.HasFlag(WasmSymbolFlags.ExplicitName);
                    switch (kind)
                    {
                        case WasmSymbolKind.Function:
                        {
                            int index = linking.Read7BitEncodedInt();
                            string name = !undefined || explicitName ? ReadWasmName(linking) : functions[index].ImportName!;
                            (index < importedFunctionCount ? result.ImportedFunctions : result.DefinedFunctions)[name] = functions[index].Type;
                            if (index >= importedFunctionCount)
                                result.FunctionBodies[name] = bodies[index - importedFunctionCount];
                            break;
                        }
                        case WasmSymbolKind.Data:
                        {
                            string name = ReadWasmName(linking);
                            if (!undefined)
                            {
                                linking.Read7BitEncodedInt();
                                linking.Read7BitEncodedInt();
                                result.DefinedData[name] = linking.Read7BitEncodedInt();
                            }
                            break;
                        }
                        case WasmSymbolKind.Section:
                            linking.Read7BitEncodedInt();
                            break;
                        default:
                            linking.Read7BitEncodedInt();
                            if (!undefined || explicitName)
                                ReadWasmName(linking);
                            break;
                    }
                }
            }
        }

        if (sections.TryGetValue(nameof(WasmSectionType.Data), out byte[]? dataSection))
        {
            using var reader = new BinaryReader(new MemoryStream(dataSection));
            for (int count = reader.Read7BitEncodedInt(); count > 0; count--)
            {
                Assert.Equal(0, reader.Read7BitEncodedInt());
                Assert.Equal(0x41, reader.ReadByte()); // i32.const
                reader.Read7BitEncodedInt();
                Assert.Equal(0x0b, reader.ReadByte()); // end
                byte[] segment = reader.ReadBytes(reader.Read7BitEncodedInt());
                result.Strings.AddRange(Encoding.UTF8.GetString(segment).Split('\0', StringSplitOptions.RemoveEmptyEntries));
            }
        }

        return result;
    }

    // Reads the generated call helper object and checks that it is a relocatable object defining every
    // call helper table symbol without exporting its functions.
    private static byte[] ReadCallHelpersObject(string directory)
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(directory, PortableCallHelpersGenerator.CallHelpersObjectFileName));
        Dictionary<string, byte[]> sections = ReadWasmObjectSections(bytes);
        Assert.False(sections.ContainsKey(nameof(WasmSectionType.Export)), "The call helpers object should not have an export section");
        string linking = Encoding.UTF8.GetString(sections["linking"]);
        Assert.All(
            [
                "_Z28callhelpers_pinvoke_overridePKcS0_", "_Z30ResolveRuntimeHelperEntrypointPKc",
                "g_ReverseThunks", "g_ReverseThunksCount",
                "g_portableCallHelperThunks", "g_portableCallHelperThunksCount",
            ],
            symbol => Assert.Contains(symbol, linking));
        return bytes;
    }

    [Theory]
    [InlineData(TargetOS.Browser)]
    [InlineData(TargetOS.Wasi)]
    public void PortableCallHelpersGeneratorProducesStableEntryPointTable(TargetOS targetOS)
    {
        string workingDirectory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            ReadyToRunCompilerContext context = WasmTestHelpers.CreateContextWithCoreLib(
                targetOS, TestPaths.SystemPrivateCoreLibPath);
            var options = new PortableCallHelpersGeneratorOptions
            {
                OutputDirectory = workingDirectory,
                TargetOS = targetOS == TargetOS.Browser ? "browser" : "wasi",
            };
            var log = new StringWriter();
            Assert.True(PortableCallHelpersGenerator.Run(context, options, new Logger(log, isVerbose: false)) == 0,
                log.ToString());
            string objectPath = Path.Combine(workingDirectory, PortableCallHelpersGenerator.CallHelpersObjectFileName);
            byte[] callHelpersObject = ReadCallHelpersObject(workingDirectory);
            if (targetOS == TargetOS.Browser)
                Assert.DoesNotContain("g_WasmPInvokeImports", Encoding.UTF8.GetString(ReadWasmObjectSections(callHelpersObject)["linking"]));

            WasmObjectSymbols table = ReadWasmObjectSymbols(callHelpersObject);
            Assert.Contains("__callhelpers_qcalls", table.DefinedData.Keys);
            Assert.Contains("GCHandle_GetTargetWithDebugValidation", table.ImportedFunctions.Keys);
            Assert.Contains("DependentHandle_GetTargetWithDebugValidation", table.ImportedFunctions.Keys);
            Assert.Contains("MarshalNative_GetIsInCooperativeGCModeFunctionPointer", table.ImportedFunctions.Keys);
            Assert.DoesNotContain("GCHandle_GetTarget", table.ImportedFunctions.Keys);
            Assert.DoesNotContain("DependentHandle_GetTarget", table.ImportedFunctions.Keys);

            // QCall targets link by their native name.
            Assert.Contains("MathF_ModF", table.ImportedFunctions.Keys);
            Assert.Contains("MathF_ModF", table.Strings);
            Assert.DoesNotContain(table.ImportedFunctions.Keys, name => name.StartsWith("RuntimeHelper_", StringComparison.Ordinal));

            // Every interpreter-to-native thunk is the node the R2R images use: managed keys share the
            // portable entry point thunk, and native keys its unmanaged form.
            string[] sharedThunks = table.DefinedFunctions.Keys.Where(name => name.StartsWith("WasmInterpreterToCompiledCodeThunk(", StringComparison.Ordinal)).ToArray();
            Assert.Contains(sharedThunks, name => name.EndsWith("p)", StringComparison.Ordinal));
            Assert.Contains(sharedThunks, name => !name.EndsWith("p)", StringComparison.Ordinal));
            Assert.All(sharedThunks, name => Assert.Contains("M" + name["WasmInterpreterToCompiledCodeThunk(".Length..^1], table.Strings));
            Assert.DoesNotContain(table.DefinedFunctions.Keys, name => name.Contains("CallFunc_", StringComparison.Ordinal));

            DateTime objectTimestamp = File.GetLastWriteTimeUtc(objectPath);
            Assert.True(PortableCallHelpersGenerator.Run(context, options, new Logger(log, isVerbose: false)) == 0,
                log.ToString());
            Assert.Equal(callHelpersObject, File.ReadAllBytes(objectPath));
            Assert.Equal(objectTimestamp, File.GetLastWriteTimeUtc(objectPath));
        }
        finally
        {
            if (Directory.Exists(workingDirectory))
                Directory.Delete(workingDirectory, recursive: true);
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(513, true)]
    public void WasiAppRelinkObjectDefinesRuntimeConfigAndOptionalR2RBuffer(int capacity, bool hasRuntimeConfig)
    {
        string workingDirectory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string runtimeConfigPath = "";
            if (hasRuntimeConfig)
            {
                runtimeConfigPath = Path.Combine(workingDirectory, "app config.json");
                File.WriteAllText(runtimeConfigPath, """
                    {"runtimeOptions": {"configProperties": {"Z": 17, "A": "caf\u00e9\n", "M": true}}}
                    """);
            }
            ReadyToRunCompilerContext context = WasmTestHelpers.CreateContextWithCoreLib(TargetOS.Wasi, TestPaths.SystemPrivateCoreLibPath);
            var options = new PortableCallHelpersGeneratorOptions
            {
                OutputDirectory = workingDirectory,
                TargetOS = "wasi",
                WasiRuntimeConfigPath = runtimeConfigPath,
                WasiR2RImageSize = capacity,
            };
            using var log = new StringWriter();
            Assert.True(PortableCallHelpersGenerator.Run(context, options, new Logger(log, isVerbose: false)) == 0, log.ToString());
            byte[] callHelpers = ReadCallHelpersObject(workingDirectory);
            Dictionary<string, byte[]> sections = ReadWasmObjectSections(callHelpers);
            List<WasmLinkingSymbol> symbols = ReadWasmLinkingSymbols(sections["linking"]);
            List<(int Start, byte[] Bytes)> segments = ReadWasmDataSegments(sections[nameof(WasmSectionType.Data)]);
            List<WasmRelocation> relocations = ReadWasmRelocations(sections["reloc.DATA"]);

            int propertyCount = hasRuntimeConfig ? 3 : 0;
            Assert.Equal(propertyCount, BinaryPrimitives.ReadInt32LittleEndian(DataAt(Symbol("g_runtimeconfig_property_count"))));
            Assert.Equal(hasRuntimeConfig ? ["A", "M", "Z"] : [], ReadStringArray("g_runtimeconfig_keys"));
            Assert.Equal(hasRuntimeConfig ? ["caf\u00e9\n", "true", "17"] : [], ReadStringArray("g_runtimeconfig_values"));

            WasmObjectSymbols objectSymbols = ReadWasmObjectSymbols(callHelpers);
            if (capacity == 0)
            {
                Assert.DoesNotContain("g_wasi_r2r_image", objectSymbols.DefinedData.Keys);
                Assert.DoesNotContain("wasi_r2r_image_cap", objectSymbols.DefinedFunctions.Keys);
            }
            else
            {
                Assert.Equal(capacity, objectSymbols.DefinedData["g_wasi_r2r_image"]);
                WasmLinkingSymbol buffer = Symbol("g_wasi_r2r_image");
                Assert.Equal(".bss", ReadWasmDataSegmentNames(sections["linking"])[buffer.Segment]);
                Assert.Equal(new byte[capacity], DataAt(buffer).Slice(0, capacity).ToArray());
                using var body = new BinaryReader(new MemoryStream(objectSymbols.FunctionBodies["wasi_r2r_image_cap"]));
                Assert.Equal(0, body.Read7BitEncodedInt()); // No locals.
                Assert.Equal(0x41, body.ReadByte()); // i32.const
                Assert.Equal(capacity, ReadSignedLeb(body));
                Assert.Equal(0x0b, body.ReadByte()); // end
            }

            WasmLinkingSymbol Symbol(string name) => Assert.Single(symbols, symbol => symbol.Name == name);
            ReadOnlySpan<byte> DataAt(WasmLinkingSymbol symbol) => segments[symbol.Segment].Bytes.AsSpan(symbol.Offset);

            string[] ReadStringArray(string name)
            {
                WasmLinkingSymbol array = Symbol(name);
                int start = segments[array.Segment].Start + array.Offset;
                string[] values = new string[propertyCount];
                for (int i = 0; i < values.Length; i++)
                {
                    int offset = start + i * sizeof(int);
                    WasmRelocation reloc = Assert.Single(relocations, reloc => reloc.Offset == offset);
                    Assert.Equal(WasmRelocationType.MemoryAddrI32, reloc.Type);
                    ReadOnlySpan<byte> utf8 = DataAt(symbols[reloc.Symbol]).Slice(reloc.Addend);
                    values[i] = Encoding.UTF8.GetString(utf8.Slice(0, utf8.IndexOf((byte)0)));
                }

                int terminatorOffset = values.Length * sizeof(int);
                Assert.Equal(0, BinaryPrimitives.ReadInt32LittleEndian(DataAt(array).Slice(terminatorOffset)));
                Assert.DoesNotContain(relocations, reloc => reloc.Offset == start + terminatorOffset);
                return values;
            }
        }
        finally
        {
            Directory.Delete(workingDirectory, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WasiRuntimeConfigOptionRejectsMissingFile(bool specifyPath)
    {
        string workingDirectory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string missingConfigPath = Path.Combine(workingDirectory, "missing app.runtimeconfig.json");
            string responseFile = Path.Combine(workingDirectory, "callhelpers.rsp");
            File.WriteAllLines(responseFile,
            [
                specifyPath ? $"--wasi-runtime-config:\"{missingConfigPath}\"" : "--wasi-runtime-config",
                "--targetos:wasi",
                "--targetarch:wasm",
                $"--generate-portable-callhelpers:{workingDirectory}",
                TestPaths.SystemPrivateCoreLibPath,
            ]);

            var driver = new R2RDriver(_output);
            R2RCompilationResult result = driver.Compile([$"@{responseFile}"]);
            if (specifyPath)
            {
                Assert.Equal(1, result.ExitCode);
                Assert.Contains("runtime configuration", result.StandardOutput);
                Assert.Contains(missingConfigPath, result.StandardOutput);
                Assert.False(File.Exists(Path.Combine(workingDirectory, PortableCallHelpersGenerator.CallHelpersObjectFileName)));
            }
            else
            {
                Assert.True(result.Success, result.StandardError);
                WasmObjectSymbols symbols = ReadWasmObjectSymbols(ReadCallHelpersObject(workingDirectory));
                Assert.Contains("g_runtimeconfig_property_count", symbols.DefinedData.Keys);
            }
        }
        finally
        {
            Directory.Delete(workingDirectory, recursive: true);
        }
    }

    [Fact]
    public void FCallDeclarationsIncludeInstanceReceiver()
    {
        ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext();
        var log = new InteropLogger(new Logger(new StringWriter(), isVerbose: false));
        var collector = new InternalCallSignatureCollector(log);
        foreach (EcmaType type in context.SystemModule.GetAllTypes().OfType<EcmaType>())
            collector.ScanType(type);

        PInvokeInfo entry = collector.Entrypoints.First(entry => !entry.Method.Signature.IsStatic);
        PInvokeTableModel table = new PInvokeTableGenerator(log).BuildPInvokeTable(context.Target, context.SystemModule, [], [entry]);
        NativeTableEntry qcall = Assert.Single(table.QCalls);
        Assert.Equal(entry.EntryPoint, qcall.Name);
        Assert.Equal(entry.EntryPoint, qcall.Symbol);

        // The leading frame argument, the receiver, the declared parameters and the trailing context argument.
        WasmValueType[] parameters = qcall.Type.Params.Types.ToArray();
        Assert.Equal(entry.Method.Signature.Length + 3, parameters.Length);
        Assert.Equal(WasmValueType.I32, parameters[0]);
        Assert.Equal(WasmValueType.I32, parameters[1]);
        Assert.Equal(WasmValueType.I32, parameters[^1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedNativeEntryPointNamesRejectCollisions(bool qcallCollision)
    {
        string source = $$"""
            using System.Runtime.CompilerServices;
            using System.Runtime.InteropServices;
            namespace First
            {
                public static class Shared
                {
                    [MethodImpl(MethodImplOptions.InternalCall)]
                    public static extern void Run();
                }
            }
            namespace Second
            {
                public static class Shared
                {
                    {{(qcallCollision ? """[DllImport("QCall", EntryPoint = "Shared_Run")]""" : "[MethodImpl(MethodImplOptions.InternalCall)]")}}
                    public static extern void Run();
                }
            }
            """;
        string workingDirectory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(workingDirectory);
        try
        {
            string input = CompileCallbackAssembly(source, Path.Combine(workingDirectory, "Collisions.dll"));
            ReadyToRunCompilerContext context = WasmTestHelpers.CreateContext(input);
            EcmaModule module = context.GetModuleForSimpleName("Collisions");
            var log = new InteropLogger(new Logger(new StringWriter(), isVerbose: false));
            var internalCalls = new InternalCallSignatureCollector(log);
            var pinvokes = new List<PInvokeInfo>();
            foreach (EcmaType type in module.GetAllTypes().OfType<EcmaType>())
            {
                internalCalls.ScanType(type);
                foreach (EcmaMethod method in type.GetMethods().OfType<EcmaMethod>())
                {
                    if (method.IsPInvoke)
                        pinvokes.Add(new PInvokeInfo("Shared_Run", "QCall", method, wasmLinkage: false));
                }
            }
            pinvokes.AddRange(internalCalls.Entrypoints);
            Assert.All(pinvokes, entry => Assert.Equal("Shared_Run", entry.EntryPoint));
            LogAsErrorException exception = Assert.Throws<LogAsErrorException>(() =>
                new PInvokeTableGenerator(log).BuildPInvokeTable(context.Target, module, [], pinvokes));
            Assert.Contains("Shared_Run", exception.Message);
            Assert.Contains("First.Shared", exception.Message);
            Assert.Contains("Second.Shared", exception.Message);
        }
        finally
        {
            Directory.Delete(workingDirectory, recursive: true);
        }
    }

    /// <summary>
    /// Builds an input assembly for the generator to scan, referencing the context's CoreLib
    /// unless the source defines its own.
    /// </summary>
    private static string CompileCallbackAssembly(string source, string outputPath, bool allowUnsafe = false, bool useCoreLibReference = true,
        bool optimize = false, bool runtimeAsync = false)
    {
        CSharpParseOptions parseOptions = runtimeAsync
            ? CSharpParseOptions.Default.WithFeatures([new KeyValuePair<string, string>("runtime-async", "on")])
            : CSharpParseOptions.Default;
        CSharpCompilation compilation = CSharpCompilation.Create(
            Path.GetFileNameWithoutExtension(outputPath),
            [CSharpSyntaxTree.ParseText(source, parseOptions)],
            useCoreLibReference ? [MetadataReference.CreateFromFile(TestPaths.SystemPrivateCoreLibPath)] : [],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: allowUnsafe,
                optimizationLevel: optimize ? OptimizationLevel.Release : OptimizationLevel.Debug));

        EmitResult result = compilation.Emit(outputPath);
        Assert.True(result.Success,
            string.Join(Environment.NewLine, result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));

        return outputPath;
    }

    private static EcmaType GetSystemType(ReadyToRunCompilerContext context, string typeName)
    {
        return (EcmaType)context.SystemModule.GetType("System"u8, System.Text.Encoding.UTF8.GetBytes(typeName));
    }

    private static DefType InstantiateVector(ReadyToRunCompilerContext context, string vectorType, WellKnownType elementType)
    {
        MetadataType openType = vectorType switch
        {
            Vector128OfT => context.SystemModule.GetType("System.Runtime.Intrinsics"u8, "Vector128`1"u8),
            Vector64OfT => context.SystemModule.GetType("System.Runtime.Intrinsics"u8, "Vector64`1"u8),
            Vector256OfT => context.SystemModule.GetType("System.Runtime.Intrinsics"u8, "Vector256`1"u8),
            Vector512OfT => context.SystemModule.GetType("System.Runtime.Intrinsics"u8, "Vector512`1"u8),
            VectorOfT => context.SystemModule.GetType("System.Numerics"u8, "Vector`1"u8),
            _ => throw new ArgumentOutOfRangeException(nameof(vectorType), vectorType, null),
        };

        return openType.MakeInstantiatedType(context.GetWellKnownType(elementType));
    }

    /// <summary>
    /// Builds an ordinary multi-field struct of the given size with only 8-byte alignment, as a
    /// stand-in for a type that must keep the by-reference struct ABI.
    /// </summary>
    private static DefType MakeAlignedEightBlob(ReadyToRunCompilerContext context, int size)
    {
        TypeDesc int64 = context.GetWellKnownType(WellKnownType.Int64);

        DefType Tuple(string arity, params TypeDesc[] args) =>
            ((MetadataType)context.SystemModule.GetType("System"u8, System.Text.Encoding.UTF8.GetBytes(arity)))
                .MakeInstantiatedType(new Instantiation(args));

        DefType blob32 = Tuple("ValueTuple`4", int64, int64, int64, int64);

        DefType result = size switch
        {
            16 => Tuple("ValueTuple`2", int64, int64),
            32 => blob32,
            64 => Tuple("ValueTuple`2", blob32, blob32),
            _ => throw new ArgumentOutOfRangeException(nameof(size), size, null),
        };

        Assert.Equal(size, result.InstanceFieldSize.AsInt);
        Assert.Equal(8, result.InstanceFieldAlignment.AsInt);
        return result;
    }

    private static DefType InstantiateMultiSlotType(ReadyToRunCompilerContext context, string typeName) =>
        typeName switch
        {
            Int128Type or UInt128Type =>
                context.SystemModule.GetType("System"u8, System.Text.Encoding.UTF8.GetBytes(typeName)),
            Decimal128Type => context.SystemModule.GetType("System.Numerics"u8, "Decimal128"u8),
            _ => InstantiateVector(context, typeName, WellKnownType.Int32),
        };

    private static MethodSignature MakeStaticVoidSignature(TypeSystemContext context, params TypeDesc[] parameters)
    {
        return new MethodSignature(
            MethodSignatureFlags.Static,
            genericParameterCount: 0,
            returnType: context.GetWellKnownType(WellKnownType.Void),
            parameters: parameters);
    }

    /// <summary>
    /// Runs the same ArgIterator the wasm R2R-to-interpreter thunk uses, returning each argument's
    /// offset relative to the start of the arguments area.
    /// </summary>
    private static List<int> GetArgumentOffsets(TypeSystemContext context, MethodSignature signature)
    {
        var (argIterator, transitionBlock) = GCRefMapBuilder.BuildArgIterator(signature, context);

        List<int> offsets = new();
        int argOffset;

        while ((argOffset = argIterator.GetNextOffset()) != TransitionBlock.InvalidOffset)
        {
            offsets.Add(argOffset - transitionBlock.OffsetOfArgs);
        }

        return offsets;
    }
}
