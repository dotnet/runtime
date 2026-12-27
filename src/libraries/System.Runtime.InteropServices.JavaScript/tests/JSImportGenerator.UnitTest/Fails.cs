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
            yield return new object?[] { CodeSnippets.DefaultReturnMarshaler<object>(), new string[] {
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of object. The generated source will not handle marshalling of the return value of method 'Import1'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of object. The generated source will not handle marshalling of the return value of method 'Export1'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
            },null };
            yield return new object?[] { CodeSnippets.DefaultReturnMarshaler("System.Func<string>"), new string[] {
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Func<string>. The generated source will not handle marshalling of the return value of method 'Import1'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Func<string>. The generated source will not handle marshalling of the return value of method 'Export1'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
            },null };
            yield return new object?[] { CodeSnippets.DefaultReturnMarshaler("System.Action"), new string[] {
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Action. The generated source will not handle marshalling of the return value of method 'Import1'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Action. The generated source will not handle marshalling of the return value of method 'Export1'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
            },null };
            yield return new object?[] { CodeSnippets.DefaultReturnMarshaler("System.Span<byte>"), new string[] {
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Span<byte>. The generated source will not handle marshalling of the return value of method 'Import1'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Span<byte>. The generated source will not handle marshalling of the return value of method 'Export1'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
            },null };
            yield return new object?[] { CodeSnippets.DefaultReturnMarshaler("System.Span<long>"), new string[] {
                "Type global::System.Span<long> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of the return value of method 'Import1'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Type global::System.Span<long> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of the return value of method 'Export1'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
            },null };
            yield return new object?[] { CodeSnippets.DefaultReturnMarshaler("System.ArraySegment<byte>"), new string[] {
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.ArraySegment<byte>. The generated source will not handle marshalling of the return value of method 'Import1'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
                "Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.ArraySegment<byte>. The generated source will not handle marshalling of the return value of method 'Export1'. For more information see https://aka.ms/dotnet-wasm-jsinterop",
            },null };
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
                $"Type global::System.Threading.Tasks.Task<int[]> cannot be marshaled as JSType.Promise<JSType.Any> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a3'. {MoreInfo}",
                // the child is not supported at the top level either
                $"Type global::System.Threading.Tasks.Task<long[]> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a4'. {MoreInfo}",
                // the nested shapes compose, but a mismatch, a Task of a Task or a missing annotation deeper down still fails
                $"Type global::System.Threading.Tasks.Task<global::System.Func<global::System.Threading.Tasks.Task<int>>> cannot be marshaled as JSType.Promise<JSType.Function<JSType.Promise<JSType.String>>> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a5'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<global::System.Func<global::System.Threading.Tasks.Task<global::System.Threading.Tasks.Task<int>>>> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a6'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<global::System.Func<global::System.Threading.Tasks.Task<int>>> cannot be marshaled as JSType.Promise<JSType.Function<>> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a16'. {MoreInfo}",
                // the annotation has another number of arguments
                $"Type global::System.Action<global::System.Threading.Tasks.Task<int>> cannot be marshaled as JSType.Function<JSType.Promise<JSType.Number>, JSType.Number> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a7'. {MoreInfo}",
                // the annotation of the child does not match its type
                $"Type global::System.Action<global::System.Threading.Tasks.Task<global::System.DateTime>> cannot be marshaled as JSType.Function<JSType.Promise<JSType.Number>> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a8'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<global::System.Action<global::System.DateTime>> cannot be marshaled as JSType.Promise<JSType.Function<JSType.Number>> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a9'. {MoreInfo}",
                // a Task of a Task stays unsupported
                $"Type global::System.Threading.Tasks.Task<global::System.Threading.Tasks.Task<int>> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a10'. {MoreInfo}",
                // a nullable child needs an annotation, and it has to match the underlying type
                $"Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Threading.Tasks.Task<int?>. The generated source will not handle marshalling of parameter 'a14'. {MoreInfo}",
                $"Type global::System.Action<int?> cannot be marshaled as JSType.Function<JSType.String> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a15'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<global::System.DateTime?> cannot be marshaled as JSType.Promise<JSType.Number> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a17'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<global::System.Guid?> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a18'. {MoreInfo}",
            ];
            Assert.Equal(expected.Order(), analyzerDiags.Select(static diagnostic => diagnostic.GetMessage()).Order());
        }

        [Fact]
        public async Task ValidateNullableFailures()
        {
            Compilation comp = TestUtils.CreateCompilation(CodeSnippets.NullablesToFail, allowUnsafe: true);
            TestUtils.AssertPreSourceGeneratorCompilation(comp);

            ImmutableArray<Diagnostic> analyzerDiags = await RunAnalyzerAsync(comp);

            const string MoreInfo = "For more information see https://aka.ms/dotnet-wasm-jsinterop";
            string[] expected =
            [
                $"Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of long?. The generated source will not handle marshalling of parameter 'a1'. {MoreInfo}",
                $"Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.DateTime?. The generated source will not handle marshalling of parameter 'a2'. {MoreInfo}",
                $"Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.DateTimeOffset?. The generated source will not handle marshalling of parameter 'a3'. {MoreInfo}",
                $"Type int? cannot be marshaled as JSType.String by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a4'. {MoreInfo}",
                $"Type global::System.Guid? is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a5'. {MoreInfo}",
                $"Type int? is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a6'. {MoreInfo}",
            ];
            Assert.Equal(expected.Order(), analyzerDiags.Select(static diagnostic => diagnostic.GetMessage()).Order());
        }

        [Fact]
        public async Task ValidateResolutionRules()
        {
            Compilation comp = TestUtils.CreateCompilation(CodeSnippets.ResolutionRulesToFail, allowUnsafe: true);
            TestUtils.AssertPreSourceGeneratorCompilation(comp);

            ImmutableArray<Diagnostic> analyzerDiags = await RunAnalyzerAsync(comp);

            const string MoreInfo = "For more information see https://aka.ms/dotnet-wasm-jsinterop";
            string[] expected =
            [
                // a Discard on a plain type, an array, a Task and a delegate
                $"'JSType.Discard' could be only used with void return argument. The generated source will not handle marshalling of parameter 'a1'. {MoreInfo}",
                $"'JSType.Discard' could be only used with void return argument. The generated source will not handle marshalling of parameter 'a2'. {MoreInfo}",
                $"'JSType.Discard' could be only used with void return argument. The generated source will not handle marshalling of parameter 'a3'. {MoreInfo}",
                // a nullable is rejected before the Discard rules
                $"Type int? is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a4'. {MoreInfo}",
                $"'JSType.Discard' could be only used with void return argument. The generated source will not handle marshalling of parameter 'a5'. {MoreInfo}",
                $"'JSType.Discard' could be only used with void return argument. The generated source will not handle marshalling of parameter 'a6'. {MoreInfo}",
                // a Discard is only for void, whatever it is in: an array, a Task or a delegate
                $"'JSType.Discard' could be only used with void return argument. The generated source will not handle marshalling of parameter 'a7'. {MoreInfo}",
                $"'JSType.Discard' could be only used with void return argument. The generated source will not handle marshalling of parameter 'a8'. {MoreInfo}",
                $"'JSType.Discard' could be only used with void return argument. The generated source will not handle marshalling of parameter 'a9'. {MoreInfo}",
                $"'JSType.Discard' could be only used with void return argument. The generated source will not handle marshalling of parameter 'a10'. {MoreInfo}",
                // a type the table has no row for is unsupported, where an object needs an annotation
                $"Type long[] is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a11'. {MoreInfo}",
                $"Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of object[]. The generated source will not handle marshalling of parameter 'a12'. {MoreInfo}",
                // a Span of an element type without a row is unsupported, annotated or not
                $"Type global::System.Span<long> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a13'. {MoreInfo}",
                $"Type global::System.Span<long> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a14'. {MoreInfo}",
                $"Only functions with up to 3 arguments are currently supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a15'. {MoreInfo}",
                $"Type global::System.Func<int, int, int, int, int> cannot be marshaled as JSType.Function<JSType.Number, JSType.Number, JSType.Number, JSType.Number> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a16'. {MoreInfo}",
                $"Type global::System.Func<int> cannot be marshaled as JSType.Function<JSType.Number, JSType.Number> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a17'. {MoreInfo}",
                // a Task without a result takes Promise<Void> only, a Task with one takes Promise<its result>
                $"Type global::System.Threading.Tasks.Task cannot be marshaled as JSType.Promise<JSType.Number> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a18'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<int> cannot be marshaled as JSType.Function<JSType.Number> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a19'. {MoreInfo}",
                // a Task result needs the annotation a plain long needs
                $"Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Threading.Tasks.Task<long>. The generated source will not handle marshalling of parameter 'a20'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<int> cannot be marshaled as JSType.Promise<JSType.Void> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a21'. {MoreInfo}",
                $"Type long[] is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a22'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<int> cannot be marshaled as JSType.Number by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a23'. {MoreInfo}",
                // a type that has an annotation it cannot have names both; a type without a row is unsupported with any annotation
                $"Type decimal is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a25'. {MoreInfo}",
                $"Type double cannot be marshaled as JSType.String by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a24'. {MoreInfo}",
                $"Type global::System.Span<byte> cannot be marshaled as JSType.Number by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a27'. {MoreInfo}",
                $"Type int[] cannot be marshaled as JSType.String by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a26'. {MoreInfo}",
            ];
            Assert.Equal(expected.Order(), analyzerDiags.Select(static diagnostic => diagnostic.GetMessage()).Order());
        }

        [Fact]
        public void ValidateFailedMethodsAreNotGenerated()
        {
            Compilation comp = TestUtils.CreateCompilation(CodeSnippets.FailingElementsToSkip, allowUnsafe: true);
            TestUtils.AssertPreSourceGeneratorCompilation(comp);

            Compilation newComp = TestUtils.RunGenerators(comp, out ImmutableArray<Diagnostic> generatorDiags,
                new Microsoft.Interop.JavaScript.JSImportGenerator(),
                new Microsoft.Interop.JavaScript.JSExportGenerator());
            Assert.Empty(generatorDiags);
            string generated = string.Join("\n", newComp.SyntaxTrees.Skip(comp.SyntaxTrees.Count()).Select(static tree => tree.ToString()));

            // a method with an element that cannot be marshaled is skipped, whatever the element is and wherever it is, and the method next to them is generated
            string[] skippedImports =
            [
                "UnsupportedParameter", "NeedsAnnotation", "WrongAnnotation", "DiscardOfNonVoid", "RefParameter", "OutParameter", "InAttribute",
                "DelegateWrongAnnotation", "NestedUnsupported", "ReturnNeedsAnnotation", "ReturnWrongAnnotation", "ReturnUnsupported",
            ];
            string[] skippedExports = ["ExportUnsupportedParameter", "ExportNeedsAnnotation", "ExportRefParameter", "ExportReturnNeedsAnnotation"];
            // an import is the partial method itself, an export is a wrapper that is named after the method
            foreach (string name in skippedImports)
            {
                Assert.DoesNotContain(" " + name + "(", generated);
            }
            foreach (string name in skippedExports)
            {
                Assert.DoesNotContain("__Wrapper_" + name + "_", generated);
            }
            Assert.Contains(" Valid(", generated);
            Assert.Contains("__Wrapper_ExportValid_", generated);

            // so the user sees the diagnostics and, for an import, that it has no implementation; and no error in code that the user did not write
            string[] errors = newComp.GetDiagnostics().Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(static diagnostic => diagnostic.Id).ToArray();
            Assert.Equal(Enumerable.Repeat("CS8795", skippedImports.Length), errors);
        }

        [Fact]
        public async Task ValidatePositions()
        {
            Compilation comp = TestUtils.CreateCompilation(CodeSnippets.PositionsToFail, allowUnsafe: true);
            TestUtils.AssertPreSourceGeneratorCompilation(comp);

            ImmutableArray<Diagnostic> analyzerDiags = await RunAnalyzerAsync(comp);

            const string MoreInfo = "For more information see https://aka.ms/dotnet-wasm-jsinterop";
            string[] expected =
            [
$"Type double cannot be marshaled as JSType.String by source-generated JavaScript interop. The generated source will not handle marshalling of the return value of method 'ImportReturnMismatch'. {MoreInfo}",
                $"Type double cannot be marshaled as JSType.String by source-generated JavaScript interop. The generated source will not handle marshalling of the return value of method 'ExportReturnMismatch'. {MoreInfo}",
                $"Type double cannot be marshaled as JSType.String by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'e1'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<long[]> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of the return value of method 'ImportReturnNested'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<long[]> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of the return value of method 'ExportReturnNested'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<long[]> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'e2'. {MoreInfo}",
                $"'JSType.Discard' could be only used with void return argument. The generated source will not handle marshalling of the return value of method 'ImportReturnDiscard'. {MoreInfo}",
                $"'JSType.Discard' could be only used with void return argument. The generated source will not handle marshalling of parameter 'e3'. {MoreInfo}",
            ];
            Assert.Equal(expected.Order(), analyzerDiags.Select(static diagnostic => diagnostic.GetMessage()).Order());
        }

        [Fact]
        public async Task ValidateDelegateBindingFailures()
        {
            Compilation comp = TestUtils.CreateCompilation(CodeSnippets.DelegateBindingToFail, allowUnsafe: true);
            TestUtils.AssertPreSourceGeneratorCompilation(comp);

            // no stub marshals a delegate that was rejected: the marshalling lambdas that are generated are the three of the two delegates in Controls
            Compilation newComp = TestUtils.RunGenerators(comp, out _,
                new Microsoft.Interop.JavaScript.JSImportGenerator(),
                new Microsoft.Interop.JavaScript.JSExportGenerator());
            string generated = string.Concat(newComp.SyntaxTrees.Select(static tree => tree.ToString()));
            Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(generated, @"static \(ref ").Count);

            ImmutableArray<Diagnostic> analyzerDiags = await RunAnalyzerAsync(comp);

            const string MoreInfo = "For more information see https://aka.ms/dotnet-wasm-jsinterop";
            string[] expected =
            [
                // an argument or the result whose annotation does not fit is the delegate's failure, wherever it is
                $"Type global::System.Action<long> cannot be marshaled as JSType.Function<JSType.String> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a1'. {MoreInfo}",
                $"Type global::System.Func<int, long> cannot be marshaled as JSType.Function<JSType.Number, JSType.String> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a2'. {MoreInfo}",
                $"Type global::System.Func<long, int> cannot be marshaled as JSType.Function<JSType.String, JSType.Number> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a3'. {MoreInfo}",
                // a Discard on an argument that is not void keeps its own message
                $"'JSType.Discard' could be only used with void return argument. The generated source will not handle marshalling of parameter 'a4'. {MoreInfo}",
                $"Type global::System.Action<global::System.DateTime> cannot be marshaled as JSType.Function<JSType.Number> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a5'. {MoreInfo}",
                // the same delegate as the result of a Task, which has always failed
                $"Type global::System.Threading.Tasks.Task<global::System.Func<int, long>> cannot be marshaled as JSType.Promise<JSType.Function<JSType.Number, JSType.String>> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a6'. {MoreInfo}",
                // a type that is supported on its own, with the JavaScript type of another: used to bind the argument as None without a diagnostic
                $"Type global::System.Action<bool> cannot be marshaled as JSType.Function<JSType.Number> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a9'. {MoreInfo}",
                $"Type global::System.Func<int, bool> cannot be marshaled as JSType.Function<JSType.Number, JSType.Number> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a10'. {MoreInfo}",
                // a delegate with arguments needs an annotation, like any other type
                $"Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Func<int, long>. The generated source will not handle marshalling of parameter 'a11'. {MoreInfo}",
                // the same failures for the return value and for an export
                $"Type global::System.Action<long> cannot be marshaled as JSType.Function<JSType.String> by source-generated JavaScript interop. The generated source will not handle marshalling of the return value of method 'ReturnedDelegate'. {MoreInfo}",
                $"Type global::System.Action<long> cannot be marshaled as JSType.Function<JSType.String> by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'e1'. {MoreInfo}",
            ];
            Assert.Equal(expected.Order(), analyzerDiags.Select(static diagnostic => diagnostic.GetMessage()).Order());

        }

        [Fact]
        public async Task ValidateInvalidTypeRules()
        {
            Compilation comp = TestUtils.CreateCompilation(CodeSnippets.InvalidTypeRulesToFail, allowUnsafe: true);
            TestUtils.AssertPreSourceGeneratorCompilation(comp);

            ImmutableArray<Diagnostic> analyzerDiags = await RunAnalyzerAsync(comp);

            const string MoreInfo = "For more information see https://aka.ms/dotnet-wasm-jsinterop";
            string[] expected =
            [
                // a type without a marshaller is named where it is, at the top level or inside another type
                $"Type global::SomeStruct is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a1'. {MoreInfo}",
                $"Type global::SomeStruct[] is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a2'. {MoreInfo}",
                $"Type global::System.Span<global::SomeStruct> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a3'. {MoreInfo}",
                $"Type global::SomeStruct? is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a4'. {MoreInfo}",
                $"Type global::SomeStruct is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a5'. {MoreInfo}",
                $"Type global::SomeStruct is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a6'. {MoreInfo}",
                $"Type global::SomeStruct is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a7'. {MoreInfo}",
                $"Type global::System.ArraySegment<global::SomeStruct> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a8'. {MoreInfo}",
                // a Discard on the type itself keeps its own message; inside another type the type that cannot be marshaled is named first
                $"'JSType.Discard' could be only used with void return argument. The generated source will not handle marshalling of parameter 'a9'. {MoreInfo}",
                $"Type global::SomeStruct is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a10'. {MoreInfo}",
                $"Type global::SomeStruct is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a11'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<global::SomeStruct[]> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'a12'. {MoreInfo}",
                $"Type int[][] is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'b1'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<int[][]> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'b2'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<global::System.Threading.Tasks.Task<int>> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'b3'. {MoreInfo}",
                $"Type global::System.Func<global::System.Span<int>> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'b4'. {MoreInfo}",
                $"Type global::System.Span<int[]> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'b5'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<global::System.ArraySegment<int[]>> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'b6'. {MoreInfo}",
                // a child of an unsupported shape fails the parent, which reports the type of the parameter
                $"Type global::System.Threading.Tasks.Task<global::System.Func<global::System.Span<int>>> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'b7'. {MoreInfo}",
                $"Type global::System.Func<global::System.Threading.Tasks.Task<global::System.Threading.Tasks.Task<int>>> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'b8'. {MoreInfo}",
                $"Type global::System.Threading.Tasks.Task<int[][]> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'b9'. {MoreInfo}",
                $"Type global::System.Action<global::System.Span<int>> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'b10'. {MoreInfo}",
                $"Type global::System.Action<global::System.Threading.Tasks.Task<global::System.Action<global::System.Span<int>>>> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'b11'. {MoreInfo}",
                // nothing in these can be marshaled: unsupported, and no request for an annotation that could not help
                $"Type global::System.Threading.Tasks.Task<long[]> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'c1'. {MoreInfo}",
                $"Type decimal is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'c2'. {MoreInfo}",
                $"Type global::System.Func<global::System.Threading.Tasks.Task<global::System.Threading.Tasks.Task<int>>> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'c3'. {MoreInfo}",
            ];
            Assert.Equal(expected.Order(), analyzerDiags.Select(static diagnostic => diagnostic.GetMessage()).Order());
        }

        [Fact]
        public async Task ValidateInOutRefParameters()
        {
            Compilation comp = TestUtils.CreateCompilation(CodeSnippets.InOutRefParametersToFail, allowUnsafe: true);
            TestUtils.AssertPreSourceGeneratorCompilation(comp);

            ImmutableArray<Diagnostic> analyzerDiags = await RunAnalyzerAsync(comp);

            const string MoreInfo = "For more information see https://aka.ms/dotnet-wasm-jsinterop";
            const string InOutRef = "Parameters with 'in', 'out' and 'ref' modifiers are not supported by source-generated JavaScript interop.";
            string[] expected =
            [
                // the modifier is reported whatever the type is: one that needs an annotation, one that cannot be described, one that is not supported
                $"{InOutRef} The generated source will not handle marshalling of parameter 'a1'. {MoreInfo}",
                $"{InOutRef} The generated source will not handle marshalling of parameter 'a2'. {MoreInfo}",
                $"{InOutRef} The generated source will not handle marshalling of parameter 'a3'. {MoreInfo}",
                // an [In] or [Out] attribute is a modifier too
                $"{InOutRef} The generated source will not handle marshalling of parameter 'a4'. {MoreInfo}",
                $"{InOutRef} The generated source will not handle marshalling of parameter 'a5'. {MoreInfo}",
                $"{InOutRef} The generated source will not handle marshalling of parameter 'b1'. {MoreInfo}",
                $"Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of long. The generated source will not handle marshalling of parameter 'b2'. {MoreInfo}",
                $"{InOutRef} The generated source will not handle marshalling of parameter 'e1'. {MoreInfo}",
                $"Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of long. The generated source will not handle marshalling of parameter 'e2'. {MoreInfo}",
            ];
            Assert.Equal(expected.Order(), analyzerDiags.Select(static diagnostic => diagnostic.GetMessage()).Order());
        }

        [Fact]
        public async Task ValidateInvalidDeclarations()
        {
            Compilation comp = TestUtils.CreateCompilation(CodeSnippets.InvalidDeclarationsToFail, allowUnsafe: true);
            // the compiler objects to the partial methods in classes that are not partial, and to a partial method without an implementation
            TestUtils.AssertPreSourceGeneratorCompilation(comp, "CS0751", "CS0260", "CS0759", "CS0311", "CS0315");

            // the generators skip a method whose declaration is invalid and generate the rest
            Compilation newComp = TestUtils.RunGenerators(comp, out ImmutableArray<Diagnostic> generatorDiags,
                new Microsoft.Interop.JavaScript.JSImportGenerator(),
                new Microsoft.Interop.JavaScript.JSExportGenerator());
            Assert.Empty(generatorDiags);
            string generated = string.Join("\n", newComp.SyntaxTrees.Skip(comp.SyntaxTrees.Count()).Select(static tree => tree.ToString()));
            Assert.Contains("ImportValid", generated);
            Assert.Contains("ExportValid", generated);
            Assert.Contains("ImportInNestedPartial", generated);
            Assert.DoesNotContain("ImportGeneric", generated);
            Assert.DoesNotContain("ImportRefReturnUnsupported", generated);
            Assert.DoesNotContain("ImportInstance", generated);
            Assert.DoesNotContain("ImportWithBody", generated);
            Assert.DoesNotContain("RefReturn", generated);
            Assert.DoesNotContain("RefReadonlyReturn", generated);
            Assert.DoesNotContain("ExportGeneric", generated);
            Assert.DoesNotContain("ExportInstance", generated);
            Assert.DoesNotContain("ExportPartial", generated);
            Assert.DoesNotContain("InNotPartial", generated);

            // the analyzer reports each failure on the identifier of the method, or of the parameter that is the problem
            ImmutableArray<Diagnostic> analyzerDiags = await RunAnalyzerAsync(comp);
            string[] actual = analyzerDiags
                .Select(static diagnostic => $"{diagnostic.Id} {diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan)}: {diagnostic.GetMessage()}")
                .Order()
                .ToArray();
            const string MoreInfo = "For more information see https://aka.ms/dotnet-wasm-jsinterop";
            const string ImportShape = "should be 'static', 'partial', and non-generic when marked with 'JSImportAttribute'.";
            const string ExportShape = "should be 'static', non-partial and non-generic when marked with 'JSExportAttribute'.";
            string Ignored(string method) => $"JavaScript interop source generation will ignore method '{method}'. {MoreInfo}";
            string RefReturn(string method) => $"The specified 'ref return' configuration for the return value of method '{method}' is not supported by source-generated JavaScript interop. {MoreInfo}";
            string NotPartial(string method, string type) => $"Method '{method}' is contained in a type '{type}' that is not marked 'partial'. {Ignored(method)}";
            // each failure is reported, on its own: a parameter that needs an annotation next to a generic method (ImportGenericAndLong), and a generic method that returns by ref
            string[] expected =
            [
                $"SYSLIB1070 ImportGeneric: Method 'ImportGeneric' {ImportShape} {Ignored("ImportGeneric")}",
                $"SYSLIB1070 ImportGenericAndLong: Method 'ImportGenericAndLong' {ImportShape} {Ignored("ImportGenericAndLong")}",
                $"SYSLIB1070 ImportGenericMalformed: Method 'ImportGenericMalformed' {ImportShape} {Ignored("ImportGenericMalformed")}",
                $"SYSLIB1070 ImportGenericRefReturn: Method 'ImportGenericRefReturn' {ImportShape} {Ignored("ImportGenericRefReturn")}",
                $"SYSLIB1070 ImportInNotPartial: {NotPartial("ImportInNotPartial", "NotPartial")}",
                $"SYSLIB1070 ImportInNotPartialInner: {NotPartial("ImportInNotPartialInner", "NotPartialInner")}",
                $"SYSLIB1070 ImportInstance: Method 'ImportInstance' {ImportShape} {Ignored("ImportInstance")}",
                $"SYSLIB1070 ImportWithBody: Method 'ImportWithBody' {ImportShape} {Ignored("ImportWithBody")}",
                $"SYSLIB1071 ExportGeneric: Method 'ExportGeneric' {ExportShape} {Ignored("ExportGeneric")}",
                $"SYSLIB1071 ExportInNotPartial: {NotPartial("ExportInNotPartial", "NotPartial")}",
                $"SYSLIB1071 ExportInstance: Method 'ExportInstance' {ExportShape} {Ignored("ExportInstance")}",
                $"SYSLIB1071 ExportPartial: Method 'ExportPartial' {ExportShape} {Ignored("ExportPartial")}",
                // a ref return is part of the declaration too
                $"SYSLIB1072 a1: Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of long. The generated source will not handle marshalling of parameter 'a1'. {MoreInfo}",
                // the failures of the elements are reported next to the invalid declaration, whatever the declaration is
                $"SYSLIB1072 a2: The 'JSMarshalAs' annotation is not made of 'JSType' types. The generated source will not handle marshalling of parameter 'a2'. {MoreInfo}",
                $"SYSLIB1072 a3: Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of object. The generated source will not handle marshalling of parameter 'a3'. {MoreInfo}",
                $"SYSLIB1073 ExportRefReturn: {RefReturn("Basic.ExportRefReturn(int)")}",
                $"SYSLIB1073 ImportGenericRefReturn: {RefReturn("Basic.ImportGenericRefReturn<T>(int)")}",
                $"SYSLIB1073 ImportRefReadonlyReturn: {RefReturn("Basic.ImportRefReadonlyReturn(int)")}",
                $"SYSLIB1073 ImportRefReturn: {RefReturn("Basic.ImportRefReturn(int)")}",
                $"SYSLIB1073 ImportRefReturnUnsupported: {RefReturn("Basic.ImportRefReturnUnsupported(object)")}",
            ];
            Assert.Equal(expected, actual);
        }

        [Fact]
        public async Task ValidateSpanAndTaskMixing()
        {
            Compilation comp = TestUtils.CreateCompilation(CodeSnippets.SpanAndTaskMixingToFail, allowUnsafe: true);
            TestUtils.AssertPreSourceGeneratorCompilation(comp);

            // a method with any failure is skipped: there is nothing valid to generate for it, and that includes a Span that fails for its own reason
            Compilation newComp = TestUtils.RunGenerators(comp, out ImmutableArray<Diagnostic> generatorDiags,
                new Microsoft.Interop.JavaScript.JSImportGenerator(),
                new Microsoft.Interop.JavaScript.JSExportGenerator());
            Assert.Empty(generatorDiags);
            string generated = string.Join("\n", newComp.SyntaxTrees.Skip(comp.SyntaxTrees.Count()).Select(static tree => tree.ToString()));
            foreach (string skipped in new[] { "AnnotatedSpan", "UnannotatedSpan", "UndescribedSpan", "ByRefSpan", "SpanWithOtherParameter", "ExportedSpan", "SpanWithUnsupported" })
            {
                Assert.DoesNotContain(" " + skipped + "(", generated);
            }
            foreach (string kept in new[] { "SegmentWithTask", "SpanWithoutTask", "TaskWithoutSpan" })
            {
                Assert.Contains(" " + kept + "(", generated);
            }

            ImmutableArray<Diagnostic> analyzerDiags = await RunAnalyzerAsync(comp);

            const string MoreInfo = "For more information see https://aka.ms/dotnet-wasm-jsinterop";
            string[] expected =
            [
                // the Task return of a method that takes a Span is the element that is reported, and the Span keeps its own diagnostics
                $"Marshaling 'Span' on method which returns 'Task' is not supported. The generated source will not handle marshalling of the return value of method 'AnnotatedSpan'. {MoreInfo}",
                $"Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of global::System.Span<int>. The generated source will not handle marshalling of parameter 'm2'. {MoreInfo}",
                // a Span that does not resolve is reported for that, not for the rule: it needs a Task return and a Span that both resolve
                $"Type global::System.Span<int[]> is not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'm3'. {MoreInfo}",
                // a Span with a ref modifier is reported for the modifier, like any parameter that has one, and is not a Span for this rule
                $"Parameters with 'in', 'out' and 'ref' modifiers are not supported by source-generated JavaScript interop. The generated source will not handle marshalling of parameter 'm4'. {MoreInfo}",
                $"Marshaling 'Span' on method which returns 'Task' is not supported. The generated source will not handle marshalling of the return value of method 'SpanWithOtherParameter'. {MoreInfo}",
                $"Marshaling 'Span' on method which returns 'Task' is not supported. The generated source will not handle marshalling of the return value of method 'ExportedSpan'. {MoreInfo}",
                // the rule and a parameter that fails for another reason are both reported
                $"Marshaling 'Span' on method which returns 'Task' is not supported. The generated source will not handle marshalling of the return value of method 'SpanWithUnsupported'. {MoreInfo}",
                $"Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of object. The generated source will not handle marshalling of parameter 'other'. {MoreInfo}",
            ];
            Assert.Equal(expected.Order(), analyzerDiags.Select(static diagnostic => diagnostic.GetMessage()).Order());        }

        [Fact]
        public async Task ValidateMalformedAnnotations()
        {
            Compilation comp = TestUtils.CreateCompilation(CodeSnippets.MalformedAnnotations, allowUnsafe: true);
            TestUtils.AssertPreSourceGeneratorCompilation(comp, "CS0311", "CS0315");

            // a generator that throws reports CS8785 and generates nothing, not even the stubs it could have generated
            // a method with an annotation that cannot be read is skipped, and the rest is generated
            Compilation newComp = TestUtils.RunGenerators(comp, out ImmutableArray<Diagnostic> generatorDiags,
                new Microsoft.Interop.JavaScript.JSImportGenerator(),
                new Microsoft.Interop.JavaScript.JSExportGenerator());
            Assert.DoesNotContain(generatorDiags, static diagnostic => diagnostic.Id == "CS8785");
            string generated = string.Join("\n", newComp.SyntaxTrees.Skip(comp.SyntaxTrees.Count()).Select(static tree => tree.ToString()));
            Assert.Contains("Import2", generated);
            Assert.DoesNotContain("Import1", generated);
            Assert.DoesNotContain("Import3", generated);
            Assert.DoesNotContain("Import4", generated);
            Assert.DoesNotContain("Import5", generated);
            Assert.DoesNotContain("Export1", generated);

            ImmutableArray<Diagnostic> analyzerDiags = await RunAnalyzerAsync(comp);

            const string MoreInfo = "For more information see https://aka.ms/dotnet-wasm-jsinterop";
            string[] expected =
            [
                $"The 'JSMarshalAs' annotation is not made of 'JSType' types. The generated source will not handle marshalling of parameter 'a1'. {MoreInfo}",
                $"The 'JSMarshalAs' annotation is not made of 'JSType' types. The generated source will not handle marshalling of parameter 'a2'. {MoreInfo}",
                $"The 'JSMarshalAs' annotation is not made of 'JSType' types. The generated source will not handle marshalling of parameter 'a3'. {MoreInfo}",
                $"The 'JSMarshalAs' annotation is not made of 'JSType' types. The generated source will not handle marshalling of parameter 'a4'. {MoreInfo}",
                // the return value, an export, inside a function and inside an array
                $"The 'JSMarshalAs' annotation is not made of 'JSType' types. The generated source will not handle marshalling of the return value of method 'Import3'. {MoreInfo}",
                $"The 'JSMarshalAs' annotation is not made of 'JSType' types. The generated source will not handle marshalling of parameter 'e1'. {MoreInfo}",
                $"The 'JSMarshalAs' annotation is not made of 'JSType' types. The generated source will not handle marshalling of parameter 'c1'. {MoreInfo}",
                $"The 'JSMarshalAs' annotation is not made of 'JSType' types. The generated source will not handle marshalling of parameter 'c2'. {MoreInfo}",
                // next to a parameter that fails for another reason: both are reported
                $"The 'JSMarshalAs' annotation is not made of 'JSType' types. The generated source will not handle marshalling of parameter 'b1'. {MoreInfo}",
                $"Please annotate the argument with 'JSMarshalAsAttribute' to specify marshaling of object. The generated source will not handle marshalling of parameter 'b2'. {MoreInfo}",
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
