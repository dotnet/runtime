// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.RegularExpressions;

using ILCompiler;
using Internal.Pgo;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;
using Microsoft.Diagnostics.Tools.Pgo;
using Microsoft.Diagnostics.Tracing.Parsers.Clr;

using Xunit;

namespace DotNetPgo.Tests
{
    public sealed class MethodListMibcTests
    {
        private static readonly string s_dotnetPgoPath = typeof(PgoFileType).Assembly.Location;
        private static readonly string[] s_platformReferences =
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator);
        private static readonly string s_testAssemblyPath = typeof(MethodListMibcTests).Assembly.Location;
        private static readonly string s_testAssemblyName = typeof(MethodListMibcTests).Assembly.GetName().Name;

        [Theory]
        [InlineData("wasm", 4, 0x123400UL, 32, MethodFlags.Jitted, 0x06000001, true)]
        [InlineData("wasm", 4, 0x123400UL, 32, MethodFlags.Jitted | MethodFlags.Generic, 0x06000001, true)]
        [InlineData("x86", 4, 0x123400UL, 32, MethodFlags.Jitted, 0x06000001, false)]
        [InlineData("wasm", 8, 0x123400UL, 32, MethodFlags.Jitted, 0x06000001, false)]
        [InlineData("wasm", 4, 0UL, 32, MethodFlags.Jitted, 0x06000001, false)]
        [InlineData("wasm", 4, 0x123400UL, 0, MethodFlags.Jitted, 0x06000001, false)]
        [InlineData("wasm", 4, 0x80000001UL, 32, MethodFlags.Jitted, 0x06000001, false)]
        [InlineData("wasm", 4, 0x123400UL, 32, MethodFlags.None, 0x06000001, false)]
        [InlineData("wasm", 4, 0x123400UL, 32, MethodFlags.Jitted | MethodFlags.Dynamic, 0x06000001, false)]
        [InlineData("wasm", 4, 0x123400UL, 32, MethodFlags.Jitted | MethodFlags.JitHelper, 0x06000001, false)]
        [InlineData("wasm", 4, 0x100000000UL, 32, MethodFlags.Jitted, 0x06000001, false)]
        [InlineData("wasm", 4, 0x123400UL, 32, MethodFlags.Jitted, 0x0A000001, false)]
        [InlineData("wasm", 4, 0x123400UL, 32, MethodFlags.Jitted, 0x06000000, false)]
        [InlineData("wasm", 4, 0x123400UL, 32, MethodFlags.Jitted, 0, false)]
        public void InterpretedPresenceRequiresWasmCodeRangeAndMetadataIdentity(string architecture, int pointerSize,
            ulong startAddress, int methodSize, MethodFlags flags, int methodToken, bool expected)
        {
            Type program = typeof(PgoFileType).Assembly.GetType("Microsoft.Diagnostics.Tools.Pgo.Program", throwOnError: true);
            MethodInfo classify = program.GetMethod("IsWasmInterpretedMethodRange", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.Equal(expected, (bool)classify.Invoke(null,
                [architecture, pointerSize, startAddress, methodSize, flags, methodToken]));
        }

        [Theory]
        [InlineData(true, true, false, true, null, null)]
        [InlineData(true, false, true, true, "no interpreted methods were added", null)]
        [InlineData(true, false, false, false, null, "No data in trace")]
        [InlineData(false, false, true, true, null, null)]
        [InlineData(false, true, false, false, null, "No data in trace")]
        public void ValidatesInterpretedRundownAvailability(
            bool includeInterpretedRundown,
            bool hasMethodLoadRanges,
            bool hasOtherPgoData,
            bool expectedValid,
            string expectedWarningFragment,
            string expectedErrorFragment)
        {
            bool valid = Program.ValidateInterpretedRundownAvailability(
                includeInterpretedRundown,
                hasMethodLoadRanges,
                hasOtherPgoData,
                out string warning,
                out string error);

            Assert.Equal(expectedValid, valid);
            if (expectedWarningFragment is null)
            {
                Assert.Null(warning);
            }
            else
            {
                Assert.Contains(expectedWarningFragment, warning, StringComparison.OrdinalIgnoreCase);
            }

            if (expectedErrorFragment is null)
            {
                Assert.Null(error);
            }
            else
            {
                Assert.Contains(expectedErrorFragment, error, StringComparison.OrdinalIgnoreCase);
            }
        }

        [Theory]
        [InlineData(nameof(MethodListTargets.Overloaded), true, "(class System.String)", @"\(class System\.String\)$", true)]
        [InlineData(nameof(MethodListTargets.Overloaded), false, "(int32)", @"\(class System\.String\)$", false)]
        [InlineData(nameof(MethodListTargets.Generic), false, "(!!0)", @"\(!!0\)$", true)]
        [InlineData(nameof(MethodListTargets.SignatureFilterTarget), false, "(unsigned int32,class System.String[]&,value class System.DateTime)", @"\(unsigned int32,class System\.String\[\]&,value class System\.DateTime\)$", true)]
        public void MethodFiltersMatchWithOrWithoutAnEventSignature(
            string methodName, bool stringOverload, string eventParameters, string pattern, bool match)
        {
            string coreLibPath = typeof(object).Assembly.Location;
            using var context = new MethodListTypeSystemContext(
                [coreLibPath, Path.Combine(Path.GetDirectoryName(coreLibPath), "System.Runtime.dll"), s_testAssemblyPath]);
            var module = (EcmaModule)context.ResolveAssembly(new AssemblyNameInfo(s_testAssemblyName), throwIfNotFound: true);
            MetadataType type = module.GetType("DotNetPgo.Tests"u8, "MethodListTargets"u8);
            MethodDesc method = Assert.Single(type.GetMethods(), m => m.GetName() == methodName &&
                (methodName != nameof(MethodListTargets.Overloaded) || m.Signature[0].IsString == stringOverload));
            string qualifiedName = $"DotNetPgo.Tests.MethodListTargets.{methodName}";
            string eventName = qualifiedName + eventParameters;
            var regex = new Regex($"^{Regex.Escape(qualifiedName)}{pattern}");

            Assert.Equal(match, Program.PassesMethodFilter(regex, null, eventName, method));
            Assert.Equal(match, Program.PassesMethodFilter(regex, null, null, method));
            Assert.Equal(!match, Program.PassesMethodFilter(null, regex, eventName, method));
            Assert.Equal(!match, Program.PassesMethodFilter(null, regex, null, method));
        }

        [Fact]
        public void MergesObservedInstrumentationAllocationsForOneMethod()
        {
            PgoSchemaElem[] unusedInlinee = [Counter(PgoInstrumentationKind.EdgeLongCount, 0, 0, 4)];
            PgoSchemaElem[] firstEdges = [Counter(PgoInstrumentationKind.EdgeLongCount, 0, 3, 4)];
            PgoSchemaElem[] secondEdges = [Counter(PgoInstrumentationKind.EdgeLongCount, 0, 5, 4), Counter(PgoInstrumentationKind.EdgeLongCount, 4, 2, 9)];
            PgoSchemaElem[] interpreterBlocks = [Counter(PgoInstrumentationKind.BasicBlockIntCount, 0, 7)];

            Assert.Same(unusedInlinee, Merge(unusedInlinee));
            Assert.Null(Merge(unusedInlinee, [Counter(PgoInstrumentationKind.BasicBlockIntCount, 0, 0)]));
            Assert.Same(interpreterBlocks, Merge(unusedInlinee, interpreterBlocks));
            PgoSchemaElem[] merged = Merge(firstEdges, unusedInlinee, secondEdges);
            Assert.Equal(new[] { (0, 4, 8L), (4, 9, 2L) }, merged.Select(element => (element.ILOffset, element.Other, element.DataLong)));
            Assert.All(merged, element => Assert.Equal(PgoInstrumentationKind.EdgeLongCount, element.InstrumentationKind));

            TypeSystemEntityOrUnknown empty = new TypeSystemEntityOrUnknown(0), observedType = new TypeSystemEntityOrUnknown(0x800001), collectibleType = new TypeSystemEntityOrUnknown(0x800002);
            static PgoSchemaElem Table<T>(PgoInstrumentationKind kind, params T[] entries)
                => new PgoSchemaElem { InstrumentationKind = kind, ILOffset = 8, Count = entries.Length, DataObject = entries };
            static T[] TableAt<T>(PgoSchemaElem[] schema, PgoInstrumentationKind kind)
                => (T[])Assert.Single(schema, element => element.InstrumentationKind == kind).DataObject;
            const int ClassFlag = unchecked((int)ClassProfileFlags.IsClass);
            PgoSchemaElem[] partialTypes =
            [
                Counter(PgoInstrumentationKind.HandleHistogramLongCount, 8, 2, ClassFlag), Table(PgoInstrumentationKind.HandleHistogramTypes, observedType, collectibleType, empty, empty),
            ];
            PgoSchemaElem[] trimmed = Merge(partialTypes);
            Assert.Equal(new[] { observedType, collectibleType }, TableAt<TypeSystemEntityOrUnknown>(trimmed, PgoInstrumentationKind.HandleHistogramTypes));
            Assert.Equal(4, ((Array)partialTypes[1].DataObject).Length);

            PgoSchemaElem[] fullTypes = [Counter(PgoInstrumentationKind.HandleHistogramLongCount, 8, 10, ClassFlag), Table(PgoInstrumentationKind.HandleHistogramTypes, observedType, observedType, collectibleType, observedType)];
            Assert.Same(fullTypes, Merge(fullTypes));
            PgoSchemaElem[] unreachedTypes = [Counter(PgoInstrumentationKind.EdgeLongCount, 0, 1, 4), Counter(PgoInstrumentationKind.HandleHistogramLongCount, 8, 0, ClassFlag), Table(PgoInstrumentationKind.HandleHistogramTypes, empty, empty)];
            Assert.DoesNotContain(Merge(unreachedTypes), element => element.InstrumentationKind == PgoInstrumentationKind.HandleHistogramTypes);

            PgoSchemaElem[] mergedTypes = Merge(partialTypes, [Counter(PgoInstrumentationKind.HandleHistogramLongCount, 8, 1, ClassFlag), Table(PgoInstrumentationKind.HandleHistogramTypes, observedType, empty, empty, empty)]);
            Assert.Equal(3, Assert.Single(mergedTypes, element => element.InstrumentationKind == PgoInstrumentationKind.HandleHistogramLongCount).DataLong);
            Assert.Equal(new[] { observedType, collectibleType, observedType }, TableAt<TypeSystemEntityOrUnknown>(mergedTypes, PgoInstrumentationKind.HandleHistogramTypes));

            PgoSchemaElem[] methods = [Counter(PgoInstrumentationKind.HandleHistogramIntCount, 8, 1), Table(PgoInstrumentationKind.HandleHistogramMethods, observedType, empty)];
            Assert.Collection(Merge(partialTypes, methods, partialTypes, methods),
                count => Assert.Equal(4, count.DataLong),
                table => Assert.Equal(PgoInstrumentationKind.HandleHistogramTypes, table.InstrumentationKind),
                count => Assert.Equal(2, count.DataLong),
                table => Assert.Equal(PgoInstrumentationKind.HandleHistogramMethods, table.InstrumentationKind));

            PgoSchemaElem[] firstValue = [Counter(PgoInstrumentationKind.ValueHistogramLongCount, 8, 1), Table(PgoInstrumentationKind.ValueHistogram, 17, 0)];
            PgoSchemaElem[] secondValue = [Counter(PgoInstrumentationKind.ValueHistogramLongCount, 8, 1), Table(PgoInstrumentationKind.ValueHistogram, 23, 0)];
            var stream = new NumericProfileStream();
            PgoProcessor.EncodePgoData(Merge(firstValue), stream, emitAllElementsUnconditionally: true);
            PgoSchemaElem singleValue = Assert.Single(PgoProcessor.ParsePgoData(stream, stream.Values, longsAreCompressed: false),
                element => element.InstrumentationKind == PgoInstrumentationKind.ValueHistogram);
            Assert.Equal(17, singleValue.DataLong);
            Assert.Equal(new[] { 17, 23 }, TableAt<int>(Merge(firstValue, secondValue), PgoInstrumentationKind.ValueHistogram));
        }

        [Theory]
        [InlineData(3, PgoInstrumentationKind.EdgeLongCount, 3)]
        [InlineData(0, PgoInstrumentationKind.BasicBlockIntCount, 7)]
        public void MergeMixedInstrumentationKeepsObservedFlowCountsAndHistograms(long edgeCount, PgoInstrumentationKind expectedKind, long expectedCount)
        {
            PgoSchemaElem[] edges =
            [
                Counter(PgoInstrumentationKind.EdgeLongCount, 0, edgeCount, 4),
                Counter(PgoInstrumentationKind.ValueHistogramIntCount, 8, 1),
                Counter(PgoInstrumentationKind.ValueHistogram, 8, 17),
            ];
            PgoSchemaElem[] blocks =
            [
                Counter(PgoInstrumentationKind.BasicBlockIntCount, 0, 7),
                Counter(PgoInstrumentationKind.ValueHistogramIntCount, 8, 1),
                Counter(PgoInstrumentationKind.ValueHistogram, 8, 23),
            ];

            PgoSchemaElem[] merged = Merge(edges, blocks);

            Assert.Equal(3, merged.Length);
            Assert.Equal(expectedCount, Assert.Single(merged, element => element.InstrumentationKind == expectedKind).DataLong);
            Assert.Equal(2, Assert.Single(merged, element => element.InstrumentationKind == PgoInstrumentationKind.ValueHistogramIntCount).DataLong);
            Assert.Equal(new[] { 17, 23 }, (int[])Assert.Single(merged, element => element.InstrumentationKind == PgoInstrumentationKind.ValueHistogram).DataObject);
        }

        private static PgoSchemaElem Counter(PgoInstrumentationKind kind, int ilOffset, long value, int other = 0)
            => new PgoSchemaElem { InstrumentationKind = kind, ILOffset = ilOffset, Other = other, Count = 1, DataLong = value };

        private static PgoSchemaElem[] Merge(params PgoSchemaElem[][] profiles)
        {
            Type program = typeof(PgoFileType).Assembly.GetType("Microsoft.Diagnostics.Tools.Pgo.Program", throwOnError: true);
            object[] arguments = [profiles.ToList(), null];
            if (!(bool)program.GetMethod("TryMergeInstrumentationData", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, arguments))
                throw new InvalidOperationException("Incompatible instrumentation data.");

            return (PgoSchemaElem[])arguments[1];
        }

        private sealed class NumericProfileStream : IPgoEncodedValueEmitter<int, int>, IPgoSchemaDataLoader<int, int>
        {
            public List<long> Values { get; } = new List<long>();

            public void EmitLong(long value, long previousValue) => Values.Add(value);
            public bool EmitDone() => false;
            public void EmitType(int type, int previousValue) => throw new NotSupportedException();
            public void EmitMethod(int method, int previousValue) => throw new NotSupportedException();
            public int TypeFromLong(long input) => throw new NotSupportedException();
            public int MethodFromLong(long input) => throw new NotSupportedException();
        }

        [Fact]
        public void CreatesDeterministicMibcAndRoundTripsThroughDump()
        {
            using var directory = new TemporaryDirectory();
            string firstMethodList = directory.WriteJson(
                "first.json",
                CreateDocument(
                    Method(nameof(MethodListTargets.Generic), [QualifiedName(typeof(int))], [QualifiedName(typeof(int))]),
                    Method("Hidden"),
                    Method(nameof(MethodListTargets.Overloaded), parameterTypes: [QualifiedName(typeof(string))])));
            string secondMethodList = directory.WriteJson(
                "second.json",
                CreateDocument(
                    Method(nameof(MethodListTargets.Overloaded), parameterTypes: [QualifiedName(typeof(string))]),
                    Method("Hidden"),
                    Method(nameof(MethodListTargets.Generic), [QualifiedName(typeof(int))], [QualifiedName(typeof(int))])));

            string mibcPath = Path.Combine(directory.Path, "methods.mibc");

            CommandResult firstCreate = RunCreate(firstMethodList, mibcPath);
            AssertSuccess(firstCreate);
            Assert.Contains($"Validated {mibcPath}", firstCreate.StandardOutput, StringComparison.Ordinal);
            byte[] firstMibc = File.ReadAllBytes(mibcPath);
            AssertSuccess(RunCreate(secondMethodList, mibcPath));
            Assert.Equal(firstMibc, File.ReadAllBytes(mibcPath));

            string dumpPath = Path.Combine(directory.Path, "dump.json");
            AssertSuccess(Run("dump", "--input", mibcPath, "--output", dumpPath));

            using JsonDocument dump = JsonDocument.Parse(File.ReadAllText(dumpPath));
            JsonElement methods = dump.RootElement.GetProperty("Methods");
            Assert.Equal(3, methods.GetArrayLength());
            Assert.All(methods.EnumerateArray(), method =>
            {
                Assert.False(method.TryGetProperty("CallWeights", out _));
                Assert.False(method.TryGetProperty("ExclusiveWeight", out _));
                Assert.False(method.TryGetProperty("InstrumentationData", out _));
            });
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MergeFiltersProfileReferencesOnlyWithAnAllowlist(bool filter)
        {
            using var directory = new TemporaryDirectory();
            string coreLibPath = typeof(object).Assembly.Location;
            using var context = new MethodListTypeSystemContext(
                [coreLibPath, Path.Combine(Path.GetDirectoryName(coreLibPath), "System.Runtime.dll"), s_testAssemblyPath]);
            var coreLib = (EcmaModule)context.SystemModule;
            var testModule = (EcmaModule)context.ResolveAssembly(new AssemblyNameInfo(s_testAssemblyName), throwIfNotFound: true);
            MetadataType appType = testModule.GetType("DotNetPgo.Tests"u8, "MethodListTargets"u8);
            TypeDesc stringType = context.GetWellKnownType(WellKnownType.String);
            TypeDesc objectType = context.GetWellKnownType(WellKnownType.Object);
            MethodDesc root = objectType.GetMethod("GetHashCode"u8, null);
            MethodDesc frameworkCallee = objectType.GetMethod("ToString"u8, null);
            MethodDesc appCallee = appType.GetMethod("Hidden"u8, null);
            MetadataType list = coreLib.GetType("System.Collections.Generic"u8, "List`1"u8);
            var schema = new PgoSchemaElem[]
            {
                new() { InstrumentationKind = PgoInstrumentationKind.EdgeLongCount, Count = 1, Other = 12, DataLong = 42 },
                new() { InstrumentationKind = PgoInstrumentationKind.HandleHistogramIntCount, ILOffset = 4, Count = 1, DataLong = 2 },
                new()
                {
                    InstrumentationKind = PgoInstrumentationKind.HandleHistogramTypes,
                    ILOffset = 4,
                    Count = 2,
                    DataObject = new TypeSystemEntityOrUnknown[] { new(stringType), new(list.MakeInstantiatedType(appType)) },
                },
                new() { InstrumentationKind = PgoInstrumentationKind.HandleHistogramIntCount, ILOffset = 8, Count = 1, DataLong = 2 },
                new()
                {
                    InstrumentationKind = PgoInstrumentationKind.HandleHistogramMethods,
                    ILOffset = 8,
                    Count = 2,
                    DataObject = new TypeSystemEntityOrUnknown[] { new(frameworkCallee), new(appCallee) },
                },
            };
            MethodProfileData[] profiles =
            [
                new(root, MethodProfilingDataFlags.ReadMethodCode, 0,
                    new Dictionary<MethodDesc, int> { [frameworkCallee] = 3, [appCallee] = 5 }, uint.MaxValue, schema),
            ];
            string input = Path.Combine(directory.Path, "input.mibc");
            string output = Path.Combine(directory.Path, "output.mibc");
            string dumpPath = Path.Combine(directory.Path, "dump.json");
            Assert.Equal(0, MibcEmitter.GenerateMibcFile(null, context, new FileInfo(input), profiles, validate: true, uncompressed: true));

            var args = new List<string> { "merge", "--input", input, "--output", output, "--compressed", "false" };
            if (filter)
            {
                args.AddRange(["--include-reference", typeof(object).Assembly.GetName().Name]);
            }
            AssertSuccess(Run(args.ToArray()));

            using var pe = new PEReader(File.OpenRead(output));
            MetadataReader metadata = pe.GetMetadataReader();
            Assert.Equal(!filter, metadata.AssemblyReferences.Any(reference =>
                metadata.StringComparer.Equals(metadata.GetAssemblyReference(reference).Name, s_testAssemblyName)));

            AssertSuccess(Run("dump", "--input", output, "--output", dumpPath));
            using JsonDocument dump = JsonDocument.Parse(File.ReadAllText(dumpPath));
            JsonElement method = Assert.Single(dump.RootElement.GetProperty("Methods").EnumerateArray());
            JsonElement calls = method.GetProperty("CallWeights");
            Assert.Equal(filter ? 1 : 2, calls.GetArrayLength());
            Assert.Contains(calls.EnumerateArray(), call => call.GetProperty("Weight").GetInt32() == 3);
            JsonElement instrumentation = method.GetProperty("InstrumentationData");
            Assert.Equal(42, instrumentation[0].GetProperty("Data").GetInt64());
            AssertHistogram(instrumentation[1], instrumentation[2], "String");
            AssertHistogram(instrumentation[3], instrumentation[4], "ToString");

            void AssertHistogram(JsonElement counter, JsonElement handles, string expectedHandle)
            {
                Assert.Equal(2, counter.GetProperty("Data").GetInt64());
                JsonElement data = handles.GetProperty("Data");
                Assert.Equal(2, data.GetArrayLength());
                Assert.Contains(expectedHandle, data[0].GetString(), StringComparison.OrdinalIgnoreCase);
                Assert.Equal(filter, data[1].GetString().StartsWith("UnknownType(", StringComparison.Ordinal));
            }
        }

        [Fact]
        public void RejectsAmbiguousMethod()
        {
            using var directory = new TemporaryDirectory();
            string methodList = directory.WriteJson(
                "ambiguous.json",
                CreateDocument(Method(nameof(MethodListTargets.Overloaded))));

            CommandResult result = RunCreate(methodList, Path.Combine(directory.Path, "ambiguous.mibc"));

            AssertFailure(result, "is ambiguous");
        }

        [Fact]
        public void RejectsDuplicateMethod()
        {
            using var directory = new TemporaryDirectory();
            Dictionary<string, object> method = Method("Hidden");
            string methodList = directory.WriteJson("duplicate.json", CreateDocument(method, method));

            CommandResult result = RunCreate(methodList, Path.Combine(directory.Path, "duplicate.mibc"));

            AssertFailure(result, "duplicate entry");
        }

        [Fact]
        public void RejectsInvalidMethodAndGenericArity()
        {
            using var directory = new TemporaryDirectory();
            string missingMethodList = directory.WriteJson(
                "missing-method.json",
                CreateDocument(Method("Missing")));
            string wrongArityMethodList = directory.WriteJson(
                "wrong-arity.json",
                CreateDocument(Method(nameof(MethodListTargets.Generic))));

            AssertFailure(
                RunCreate(missingMethodList, Path.Combine(directory.Path, "missing-method.mibc")),
                "Unable to resolve method");
            AssertFailure(
                RunCreate(wrongArityMethodList, Path.Combine(directory.Path, "wrong-arity.mibc")),
                "generic arity 0");
        }

        [Fact]
        public void RejectsInvalidJsonMissingTypeAndReference()
        {
            using var directory = new TemporaryDirectory();
            string invalidJson = Path.Combine(directory.Path, "invalid.json");
            File.WriteAllText(invalidJson, "{");
            string missingType = directory.WriteJson(
                "missing-type.json",
                CreateDocument(
                    new Dictionary<string, object>
                    {
                        ["type"] = $"Missing.Type, {s_testAssemblyName}",
                        ["name"] = "Method",
                    }));

            AssertFailure(RunCreate(invalidJson, Path.Combine(directory.Path, "invalid.mibc")), "JSON");
            AssertFailure(RunCreate(missingType, Path.Combine(directory.Path, "missing-type.mibc")), "Unable to resolve type");

            string validMethod = directory.WriteJson(
                "missing-reference.json",
                CreateDocument(Method("Hidden")));
            var arguments = new List<string>
            {
                "create-mibc-from-method-list",
                "--method-list", validMethod,
            };
            AddReferences(arguments, includeTestAssembly: false);
            arguments.AddRange(
            [
                "--output", Path.Combine(directory.Path, "missing-reference.mibc"),
                "--compressed", "false",
            ]);
            AssertFailure(Run(arguments.ToArray()), $"No reference was supplied for assembly '{s_testAssemblyName}'");
        }

        [Fact]
        public void RejectsNonMibcOutput()
        {
            using var directory = new TemporaryDirectory();
            string methodList = directory.WriteJson(
                "method.json",
                CreateDocument(Method("Hidden")));

            AssertFailure(RunCreate(methodList, Path.Combine(directory.Path, "output.bin")), "must end with '.mibc'");
        }

        [Fact]
        public void RejectsUnqualifiedConstructedGenericArgument()
        {
            using var directory = new TemporaryDirectory();
            string methodList = directory.WriteJson(
                "unqualified-generic-argument.json",
                CreateDocument(
                    new Dictionary<string, object>
                    {
                        ["type"] = "System.Collections.Generic.List`1[[System.String]], System.Private.CoreLib",
                        ["name"] = "Add",
                        ["parameterTypes"] = new[] { QualifiedName(typeof(string)) },
                    }));

            AssertFailure(
                RunCreate(methodList, Path.Combine(directory.Path, "unqualified-generic-argument.mibc")),
                "must be assembly-qualified");
        }

        private static void AssertFailure(CommandResult result, string expectedError)
        {
            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains(expectedError, result.StandardError, StringComparison.OrdinalIgnoreCase);
        }

        private static void AssertSuccess(CommandResult result)
        {
            Assert.True(
                result.ExitCode == 0,
                $"Command failed with exit code {result.ExitCode}.{Environment.NewLine}stdout:{Environment.NewLine}{result.StandardOutput}{Environment.NewLine}stderr:{Environment.NewLine}{result.StandardError}");
        }

        private static Dictionary<string, object> CreateDocument(params Dictionary<string, object>[] methods)
        {
            return new Dictionary<string, object>
            {
                ["runtime"] = "CoreCLR",
                ["os"] = "test",
                ["architecture"] = "test",
                ["methods"] = methods,
            };
        }

        private static Dictionary<string, object> Method(
            string name,
            string[] genericArguments = null,
            string[] parameterTypes = null)
        {
            var method = new Dictionary<string, object>
            {
                ["type"] = QualifiedName(typeof(MethodListTargets)),
                ["name"] = name,
            };

            if (genericArguments is not null)
            {
                method["genericArguments"] = genericArguments;
            }

            if (parameterTypes is not null)
            {
                method["parameterTypes"] = parameterTypes;
            }

            return method;
        }

        private static string QualifiedName(Type type)
        {
            return type.AssemblyQualifiedName;
        }

        private static CommandResult RunCreate(string methodList, string output)
        {
            var arguments = new List<string>
            {
                "create-mibc-from-method-list",
                "--method-list", methodList,
            };
            AddReferences(arguments, includeTestAssembly: true);
            arguments.AddRange(
            [
                "--output", output,
            ]);

            return Run(arguments.ToArray());
        }

        private static void AddReferences(List<string> arguments, bool includeTestAssembly)
        {
            var assemblyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string reference in s_platformReferences)
            {
                string assemblyName = AssemblyName.GetAssemblyName(reference).Name;
                if ((!includeTestAssembly && assemblyName == s_testAssemblyName) || !assemblyNames.Add(assemblyName))
                {
                    continue;
                }

                arguments.Add("--reference");
                arguments.Add(reference);
            }

            if (includeTestAssembly && assemblyNames.Add(s_testAssemblyName))
            {
                arguments.Add("--reference");
                arguments.Add(s_testAssemblyPath);
            }
        }

        private static CommandResult Run(params string[] arguments)
        {
            using var directory = new TemporaryDirectory();
            string responseFile = Path.Combine(directory.Path, "arguments.rsp");
            // TPA references can exceed the Windows process command-line limit.
            File.WriteAllLines(responseFile, arguments.Select(argument => "\"" + argument.Replace("\"", "\\\"") + "\""));
            var startInfo = new ProcessStartInfo
            {
                FileName = Environment.ProcessPath,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };
            startInfo.ArgumentList.Add(s_dotnetPgoPath);
            startInfo.ArgumentList.Add("@" + responseFile);

            using Process process = Process.Start(startInfo);
            string standardOutput = process.StandardOutput.ReadToEnd();
            string standardError = process.StandardError.ReadToEnd();
            process.WaitForExit();

            return new CommandResult(process.ExitCode, standardOutput, standardError);
        }

        private sealed class TemporaryDirectory : IDisposable
        {
            public TemporaryDirectory()
            {
                Path = System.IO.Path.Combine(AppContext.BaseDirectory, "test-artifacts", System.IO.Path.GetRandomFileName());
                Directory.CreateDirectory(Path);
            }

            public string Path { get; }

            public void Dispose()
            {
                Directory.Delete(Path, recursive: true);
            }

            public string WriteJson(string fileName, object value)
            {
                string path = System.IO.Path.Combine(Path, fileName);
                File.WriteAllText(path, JsonSerializer.Serialize(value));
                return path;
            }
        }

        private sealed record CommandResult(int ExitCode, string StandardOutput, string StandardError);
    }

    internal static class MethodListTargets
    {
        internal static void SignatureFilterTarget(uint value, ref string[] items, DateTime date)
        {
        }

        internal static T Generic<T>(T value) => value;

        private static void Hidden()
        {
        }

        internal static void Overloaded(int value)
        {
        }

        internal static void Overloaded(string value)
        {
        }
    }
}
