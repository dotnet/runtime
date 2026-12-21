// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading.Tasks;
using Xunit;
using Microsoft.Interop.UnitTests;
using System.Linq;

namespace JSImportGenerator.Unit.Tests
{
    public class Fails
    {
        public static IEnumerable<object?[]> CodeSnippetsToFail()
        {
            yield return new object?[] { CodeSnippets.DefaultReturnMarshaler<long>(), new string[] {
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of long. The generated source will not handle marshalling of the return value of method 'Import1'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of long. The generated source will not handle marshalling of the return value of method 'Export1'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
            },null };
            yield return new object?[] { CodeSnippets.DefaultReturnMarshaler<object>(), null, null };
            yield return new object?[] { CodeSnippets.DefaultReturnMarshaler("System.Func<string>"), null, null };
            yield return new object?[] { CodeSnippets.DefaultReturnMarshaler("System.Action"), new string[] {
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Action. The generated source will not handle marshalling of the return value of method 'Import1'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Action. The generated source will not handle marshalling of the return value of method 'Export1'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
            },null };
            yield return new object?[] { CodeSnippets.DefaultReturnMarshaler("System.Span<byte>"), null, null };
            yield return new object?[] { CodeSnippets.DefaultReturnMarshaler("System.Span<long>"), null, null };
            yield return new object?[] { CodeSnippets.DefaultReturnMarshaler("System.ArraySegment<byte>"), null, null };
            yield return new object?[] { CodeSnippets.AllMissing, new string[] {
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of object. The generated source will not handle marshalling of parameter 'a1'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of long. The generated source will not handle marshalling of parameter 'a2'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of long. The generated source will not handle marshalling of parameter 'a3'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Action. The generated source will not handle marshalling of parameter 'a4'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Func<int>. The generated source will not handle marshalling of parameter 'a5'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Span<byte>. The generated source will not handle marshalling of parameter 'a6'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.ArraySegment<byte>. The generated source will not handle marshalling of parameter 'a7'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Threading.Tasks.Task<object>. The generated source will not handle marshalling of parameter 'a8'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of object[]. The generated source will not handle marshalling of parameter 'a9'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.DateTime. The generated source will not handle marshalling of parameter 'a10'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.DateTimeOffset. The generated source will not handle marshalling of parameter 'a11'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Threading.Tasks.Task<global::System.DateTime>. The generated source will not handle marshalling of parameter 'a12'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Threading.Tasks.Task<global::System.DateTimeOffset>. The generated source will not handle marshalling of parameter 'a13'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Threading.Tasks.Task<long>. The generated source will not handle marshalling of parameter 'a14'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Threading.Tasks.Task<long>. The generated source will not handle marshalling of parameter 'a15'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.ArraySegment<float>. The generated source will not handle marshalling of parameter 'a16'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
            },null };
            yield return new object?[] { CodeSnippets.InOutRef, new string[] {
                "Parameters with 'in', 'out' and 'ref' modifiers are not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a1'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Parameters with 'in', 'out' and 'ref' modifiers are not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a2'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Parameters with 'in', 'out' and 'ref' modifiers are not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a3'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
            }, null };
        }

        [Theory]
        [MemberData(nameof(CodeSnippetsToFail))]
        public async Task ValidateFailSnippets(string source, string[]? analyzerMessages, string[]? compilerMessages)
        {
            Compilation comp = TestUtils.CreateCompilation(source, allowUnsafe: true);
            TestUtils.AssertPreSourceGeneratorCompilation(comp);

            var newComp = TestUtils.RunGenerators(comp, out var _,
                new Microsoft.Interop.JavaScript.JSImportGenerator(),
                new Microsoft.Interop.JavaScript.JSExportGenerator());
            // uncomment for debugging JSTestUtils.DumpCode(source, newComp, _);

            if (analyzerMessages != null)
            {
                ImmutableArray<Diagnostic> analyzerDiags = await RunAnalyzerAsync(comp);
                JSTestUtils.AssertMessages(analyzerDiags, analyzerMessages);
            }
            var compilationDiags = newComp.GetDiagnostics();
            if (compilerMessages != null)
            {
                JSTestUtils.AssertMessages(compilationDiags, compilerMessages);
            }
        }

        [Fact]
        public async Task ValidateNestedTypeFailures()
        {
            Compilation comp = TestUtils.CreateCompilation(CodeSnippets.NestedTaskAndDelegateSignaturesToFail, allowUnsafe: true);
            TestUtils.AssertPreSourceGeneratorCompilation(comp);

            ImmutableArray<Diagnostic> analyzerDiags = await RunAnalyzerAsync(comp);

            const string MoreInfo = "For more information see https://aka.ms/dotnet-wasm-jsinterop";
            string[] expected =
            [
                // a nested type needs an annotation
                $"Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Threading.Tasks.Task<int[]>. The generated source will not handle marshalling of parameter 'a1'. {MoreInfo}",
                $"Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Func<global::System.Threading.Tasks.Task<int>>. The generated source will not handle marshalling of parameter 'a2'. {MoreInfo}",
                // the annotation does not name the array
                $"Type global::System.Threading.Tasks.Task<int[]> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a3'. {MoreInfo}",
                // the child is not supported at the top level either
                $"Type global::System.Threading.Tasks.Task<long[]> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a4'. {MoreInfo}",
                // the nested shapes compose, but a mismatch, a Task of a Task or a missing annotation deeper down still fails
                $"Type global::System.Threading.Tasks.Task<global::System.Func<global::System.Threading.Tasks.Task<int>>> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a5'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<global::System.Func<global::System.Threading.Tasks.Task<global::System.Threading.Tasks.Task<int>>>> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a6'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<global::System.Func<global::System.Threading.Tasks.Task<int>>> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a16'. {MoreInfo}",
                // the annotation has another number of arguments
                $"Type global::System.Action<global::System.Threading.Tasks.Task<int>> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a7'. {MoreInfo}",
                // the annotation of the child does not match its type
                $"Type global::System.Action<global::System.Threading.Tasks.Task<global::System.DateTime>> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a8'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<global::System.Action<global::System.DateTime>> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a9'. {MoreInfo}",
                // a Task of a Task stays unsupported
                $"The type 'System.Threading.Tasks.Task<System.Threading.Tasks.Task<int>>' is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a10'. {MoreInfo}",
                // the generator rejects ArraySegment and Nullable as a Task result or delegate argument; the runtime accepts them
                $"The type 'System.Threading.Tasks.Task<System.ArraySegment<byte>>' is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a11'. {MoreInfo}",
                $"The type 'System.Action<System.ArraySegment<byte>>' is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a12'. {MoreInfo}",
                $"The type 'System.Func<System.ArraySegment<byte>>' is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a13'. {MoreInfo}",
                $"The type 'System.Action<int?>' is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a14'. {MoreInfo}",
                $"The type 'System.Func<int?, int?>' is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a15'. {MoreInfo}",
            ];
            Assert.Equal(expected.Order(), analyzerDiags.Select(static diagnostic => diagnostic.GetMessage()).Order());
        }

        [Fact]
        public async Task ValidateMalformedAnnotations()
        {
            Compilation comp = TestUtils.CreateCompilation(CodeSnippets.MalformedAnnotations, allowUnsafe: true);
            TestUtils.AssertPreSourceGeneratorCompilation(comp, "CS0311");

            // a generator that throws reports CS8785 and generates nothing, not even the stubs it could have generated
            TestUtils.RunGenerators(comp, out ImmutableArray<Diagnostic> generatorDiags,
                new Microsoft.Interop.JavaScript.JSImportGenerator(),
                new Microsoft.Interop.JavaScript.JSExportGenerator());
            Assert.DoesNotContain(generatorDiags, static diagnostic => diagnostic.Id == "CS8785");

            ImmutableArray<Diagnostic> analyzerDiags = await RunAnalyzerAsync(comp);

            const string MoreInfo = "For more information see https://aka.ms/dotnet-wasm-jsinterop";
            string[] expected =
            [
                $"Type global::System.Threading.Tasks.Task<string[]> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a1'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<int> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a2'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<global::System.Action<global::System.DateTime>> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a3'. {MoreInfo}",
            ];
            Assert.Equal(expected.Order(), analyzerDiags.Select(static diagnostic => diagnostic.GetMessage()).Order());
        }

        [Fact]
        public async Task ValidateRequireAllowUnsafeBlocksDiagnostic()
        {
            string source = CodeSnippets.TrivialClassDeclarations;
            Compilation comp = TestUtils.CreateCompilation(new[] { source }, allowUnsafe: false);
            TestUtils.AssertPreSourceGeneratorCompilation(comp);

            ImmutableArray<Diagnostic> analyzerDiags = await RunAnalyzerAsync(comp);

            // The errors should indicate the AllowUnsafeBlocks is required.
            Assert.True(analyzerDiags.Single(d => d.Id == "SYSLIB1074") != null);
            Assert.True(analyzerDiags.Single(d => d.Id == "SYSLIB1075") != null);
        }

        private static Task<ImmutableArray<Diagnostic>> RunAnalyzerAsync(Compilation comp)
        {
            var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(
                new Microsoft.Interop.JavaScript.JSImportDiagnosticsAnalyzer(),
                new Microsoft.Interop.JavaScript.JSExportDiagnosticsAnalyzer());
            return comp.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
        }
    }
}
