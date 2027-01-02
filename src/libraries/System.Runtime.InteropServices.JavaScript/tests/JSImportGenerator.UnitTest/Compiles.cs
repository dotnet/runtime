// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Collections.Generic;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using System;
using System.Linq;
using Xunit;
using Microsoft.Interop.UnitTests;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.CodeAnalysis.Text;
using System.Text;

namespace JSImportGenerator.Unit.Tests
{
    public class Compiles
    {
        public static IEnumerable<object[]> CodeSnippetsToCompile()
        {
            yield return new object[] { CodeSnippets.TrivialClassDeclarations };
            yield return new object[] { CodeSnippets.AllDefault };
            yield return new object[] { CodeSnippets.AllAnnotated };
            yield return new object[] { CodeSnippets.TaskAndDelegateSignatures };
            yield return new object[] { CodeSnippets.NestedTaskAndDelegateSignatures };
            yield return new object[] { CodeSnippets.ComposedTypeSignatures };
            yield return new object[] { CodeSnippets.NestedDeclarations };
            yield return new object[] { CodeSnippets.EscapedIdentifiersAndLiterals };
            yield return new object[] { CodeSnippets.DefaultReturnMarshaler<int>() };
            yield return new object[] { CodeSnippets.DefaultReturnMarshaler<byte>() };
            yield return new object[] { CodeSnippets.DefaultReturnMarshaler<bool>() };
            yield return new object[] { CodeSnippets.DefaultReturnMarshaler<char>() };
            yield return new object[] { CodeSnippets.DefaultReturnMarshaler<string>() };
            yield return new object[] { CodeSnippets.DefaultReturnMarshaler<JSObject>() };
            yield return new object[] { CodeSnippets.DefaultReturnMarshaler<Exception>() };
        }


        [Theory]
        [MemberData(nameof(CodeSnippetsToCompile))]
        public void ValidateSnippets(string source)
        {
            Compilation comp = TestUtils.CreateCompilation(source, allowUnsafe: true);
            TestUtils.AssertPreSourceGeneratorCompilation(comp);

            var newComp = TestUtils.RunGenerators(comp, out var generatorDiags,
                new Microsoft.Interop.JavaScript.JSImportGenerator(),
                new Microsoft.Interop.JavaScript.JSExportGenerator());

            // uncomment for debugging JSTestUtils.DumpCode(source, newComp, generatorDiags);

            Assert.Empty(generatorDiags);

            TestUtils.AssertPostSourceGeneratorCompilation(newComp);
        }

        [Fact]
        public void GeneratedLiteralsAndIdentifiersPreserveTheirValues()
        {
            Compilation compilation = TestUtils.CreateCompilation(CodeSnippets.EscapedIdentifiersAndLiterals);
            GeneratorDriver driver = CreateTrackedDriver(compilation);
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation generatedCompilation, out var diagnostics);
            Assert.Empty(diagnostics);
            TestUtils.AssertPostSourceGeneratorCompilation(generatedCompilation);

            GeneratorDriverRunResult result = driver.GetRunResult();
            InvocationExpressionSyntax[] imports = result.Results[0].GeneratedSources.Single().SyntaxTree.GetRoot()
                .DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(static invocation => invocation.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "BindJSFunction" })
                .ToArray();
            Assert.Equal(2, imports.Length);
            Assert.Equal("function\"\\\r\n\0\u2028", Assert.IsType<LiteralExpressionSyntax>(imports[0].ArgumentList.Arguments[0].Expression).Token.ValueText);
            Assert.Equal("module\"\\\t", Assert.IsType<LiteralExpressionSyntax>(imports[0].ArgumentList.Arguments[1].Expression).Token.ValueText);
            Assert.Equal("", Assert.IsType<LiteralExpressionSyntax>(imports[1].ArgumentList.Arguments[0].Expression).Token.ValueText);
            Assert.Equal("", Assert.IsType<LiteralExpressionSyntax>(imports[1].ArgumentList.Arguments[1].Expression).Token.ValueText);

            SyntaxNode exports = result.Results[1].GeneratedSources.Single().SyntaxTree.GetRoot();
            string[] wrappers = exports.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Select(static method => method.Identifier.ValueText)
                .Where(static name => name.StartsWith("__Wrapper_", StringComparison.Ordinal))
                .ToArray();
            Assert.Equal(2, wrappers.Length);
            Assert.StartsWith("__Wrapper_return_", wrappers[0], StringComparison.Ordinal);
            Assert.StartsWith("__Wrapper_Export_", wrappers[1], StringComparison.Ordinal);

            string[] registrations = exports.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(static invocation => invocation.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "BindManagedFunction" })
                .Select(static invocation => Assert.IsType<LiteralExpressionSyntax>(invocation.ArgumentList.Arguments[0].Expression).Token.ValueText)
                .ToArray();
            Assert.Equal(["[compilation]@namespace.@event.class:return", "[compilation]@namespace.@event.class:Export"], registrations);
        }

        [Theory]
        [InlineData(false, nameof(CodeSnippets.IncrementalGeneration))]
        [InlineData(false, nameof(CodeSnippets.TaskAndDelegateSignatures))]
        [InlineData(false, nameof(CodeSnippets.NestedTaskAndDelegateSignatures))]
        [InlineData(true, nameof(CodeSnippets.IncrementalGeneration))]
        [InlineData(true, nameof(CodeSnippets.TaskAndDelegateSignatures))]
        [InlineData(true, nameof(CodeSnippets.NestedTaskAndDelegateSignatures))]
        public void GeneratedSourcesUseValueEquality(bool changeSignature, string snippet)
        {
            // the source, a method body and its replacement, and the number of import and export stubs
            (string source, string body, string updatedBody, int[] stubs) = snippet switch
            {
                nameof(CodeSnippets.IncrementalGeneration) => (CodeSnippets.IncrementalGeneration, "=> value;", "=> value + 1;", new[] { 1, 1 }),
                nameof(CodeSnippets.TaskAndDelegateSignatures) => (CodeSnippets.TaskAndDelegateSignatures, "=> value;", "=> value ?? throw new System.InvalidOperationException();", new[] { 4, 4 }),
                // the nested annotations are trees, so this checks that equal trees compare equal
                nameof(CodeSnippets.NestedTaskAndDelegateSignatures) => (CodeSnippets.NestedTaskAndDelegateSignatures, "=> throw null;", "=> throw new System.NotImplementedException();", new[] { 7, 6 }),
                _ => throw new ArgumentOutOfRangeException(nameof(snippet)),
            };
            Compilation compilation = TestUtils.CreateCompilation(source);
            GeneratorDriver driver = CreateTrackedDriver(compilation);
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation generatedCompilation, out var diagnostics);
            Assert.Empty(diagnostics);
            TestUtils.AssertPostSourceGeneratorCompilation(generatedCompilation);
            GeneratorDriverRunResult originalResult = driver.GetRunResult();

            string updatedSource = changeSignature
                ? source.Replace("value", "renamed", StringComparison.Ordinal)
                : source.Replace(body, updatedBody, StringComparison.Ordinal);
            SyntaxTree originalTree = compilation.SyntaxTrees.Single();
            compilation = compilation.ReplaceSyntaxTree(originalTree, CSharpSyntaxTree.ParseText(updatedSource, (CSharpParseOptions)originalTree.Options));
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out generatedCompilation, out diagnostics);
            Assert.Empty(diagnostics);
            TestUtils.AssertPostSourceGeneratorCompilation(generatedCompilation);
            GeneratorDriverRunResult updatedResult = driver.GetRunResult();

            Assert.Equal(2, updatedResult.Results.Length);
            for (int i = 0; i < updatedResult.Results.Length; i++)
            {
                GeneratorRunResult generated = updatedResult.Results[i];
                var outputs = generated.TrackedSteps["GenerateSingleStub"].SelectMany(static step => step.Outputs).ToArray();
                Assert.Equal(stubs[i], outputs.Length);
                foreach (var output in outputs)
                {
                    if (i == 0)
                    {
                        Assert.EndsWith("\r\n", Assert.IsType<string>(output.Value), StringComparison.Ordinal);
                    }
                    else
                    {
                        Assert.IsType<(string Source, string Registration, string Attribute)>(output.Value);
                    }

                    if (changeSignature)
                    {
                        Assert.Equal(IncrementalStepRunReason.Modified, output.Reason);
                    }
                    else
                    {
                        Assert.True(output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged);
                    }
                }

                string originalText = Assert.Single(originalResult.Results[i].GeneratedSources).SourceText.ToString();
                string updatedText = Assert.Single(generated.GeneratedSources).SourceText.ToString();
                Assert.StartsWith("// <auto-generated/>\r\n", updatedText, StringComparison.Ordinal);
                string withoutLineEndings = updatedText.Replace("\r\n", "", StringComparison.Ordinal);
                Assert.DoesNotContain("\n", withoutLineEndings);
                Assert.DoesNotContain("\r", withoutLineEndings);
                if (changeSignature)
                {
                    Assert.NotEqual(originalText, updatedText);
                }
                else
                {
                    Assert.Equal(originalText, updatedText);
                    Assert.NotEmpty(generated.TrackedOutputSteps);
                    Assert.All(generated.TrackedOutputSteps.Values.SelectMany(static steps => steps).SelectMany(static step => step.Outputs),
                        static output => Assert.Equal(IncrementalStepRunReason.Cached, output.Reason));
                }
            }
        }

        [Theory]
        // a type argument of a delegate's annotation: two of the four stubs of each generator
        [InlineData(nameof(CodeSnippets.TaskAndDelegateSignatures), 4, 2, 4, 2)]
        // only the innermost JSType of a nested annotation, with the managed type and the outer annotation unchanged:
        // Promise<Function<Number, BigInt>> of ImportTaskOfAction, Function<Number, Promise<BigInt>> of ExportFuncOfTask, and the two imports with a nullable BigInt
        [InlineData(nameof(CodeSnippets.NestedTaskAndDelegateSignatures), 7, 3, 6, 1)]
        public void ChangingMarshallingTypeArgumentsRegeneratesAffectedSources(string snippet, int importStubs, int importsModified, int exportStubs, int exportsModified)
        {
            string source = snippet switch
            {
                nameof(CodeSnippets.TaskAndDelegateSignatures) => CodeSnippets.TaskAndDelegateSignatures,
                nameof(CodeSnippets.NestedTaskAndDelegateSignatures) => CodeSnippets.NestedTaskAndDelegateSignatures,
                _ => throw new ArgumentOutOfRangeException(nameof(snippet)),
            };
            int[] stubs = [importStubs, exportStubs];
            int[] modified = [importsModified, exportsModified];
            Compilation compilation = TestUtils.CreateCompilation(source);
            GeneratorDriver driver = CreateTrackedDriver(compilation);
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation generatedCompilation, out var diagnostics);
            Assert.Empty(diagnostics);
            TestUtils.AssertPostSourceGeneratorCompilation(generatedCompilation);
            GeneratorDriverRunResult originalResult = driver.GetRunResult();

            string updatedSource = source.Replace("JSType.BigInt", "JSType.Number", StringComparison.Ordinal);
            SyntaxTree originalTree = compilation.SyntaxTrees.Single();
            compilation = compilation.ReplaceSyntaxTree(originalTree, CSharpSyntaxTree.ParseText(updatedSource, (CSharpParseOptions)originalTree.Options));
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out generatedCompilation, out diagnostics);
            Assert.Empty(diagnostics);
            TestUtils.AssertPostSourceGeneratorCompilation(generatedCompilation);
            GeneratorDriverRunResult updatedResult = driver.GetRunResult();

            Assert.Equal(2, updatedResult.Results.Length);
            for (int i = 0; i < updatedResult.Results.Length; i++)
            {
                GeneratorRunResult generated = updatedResult.Results[i];
                var outputs = generated.TrackedSteps["GenerateSingleStub"].SelectMany(static step => step.Outputs).ToArray();
                Assert.Equal(stubs[i], outputs.Length);
                Assert.Equal(modified[i], outputs.Count(static output => output.Reason == IncrementalStepRunReason.Modified));
                Assert.Equal(stubs[i] - modified[i], outputs.Count(static output => output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged));
                Assert.NotEqual(
                    Assert.Single(originalResult.Results[i].GeneratedSources).SourceText.ToString(),
                    Assert.Single(generated.GeneratedSources).SourceText.ToString());
            }
        }

        [Fact]
        public void NoAttributedMethodsDoNotGenerateSources()
        {
            Compilation compilation = TestUtils.CreateCompilation("public class Basic { }");
            GeneratorDriver driver = CreateTrackedDriver(compilation);
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation generatedCompilation, out var diagnostics);
            Assert.Empty(diagnostics);
            TestUtils.AssertPostSourceGeneratorCompilation(generatedCompilation);
            Assert.All(driver.GetRunResult().Results, static result => Assert.Empty(result.GeneratedSources));
        }

        private static GeneratorDriver CreateTrackedDriver(Compilation compilation)
        {
            return TestUtils.CreateDriver(
                compilation,
                null,
                [new Microsoft.Interop.JavaScript.JSImportGenerator(), new Microsoft.Interop.JavaScript.JSExportGenerator()],
                new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
        }

        [Fact]
        public async Task ValidateGeneratedSourceOutput_AllAnnotatedParameters()
        {
            var test = new Test()
            {
                TestState =
                {
                    Sources = { CodeSnippets.AllAnnotated, CodeSnippets.AllAnnotatedExport },
                    GeneratedSources =
                    {
                        (typeof(Microsoft.Interop.JavaScript.JSImportGenerator),
                        "JSImports.g.cs",
                        SourceText.From("""
                            // <auto-generated/>
                            partial class Basic
                            {
                                [global::System.Diagnostics.DebuggerNonUserCode]
                                [global::System.Runtime.Versioning.SupportedOSPlatform("browser")]
                                internal static partial void Annotated(object a1, long a2, long a3, global::System.Action a4, global::System.Func<int> a5, global::System.Span<byte> a6, global::System.ArraySegment<byte> a7, global::System.Threading.Tasks.Task<object> a8, object[] a9, global::System.DateTime a10, global::System.DateTimeOffset a11, global::System.Threading.Tasks.Task<global::System.DateTime> a12, global::System.Threading.Tasks.Task<global::System.DateTimeOffset> a13, global::System.Threading.Tasks.Task<long> a14, global::System.Threading.Tasks.Task<long> a15, global::System.ArraySegment<float> a16)
                                {
                                    unsafe
                                    {
                                        if (__signature_Annotated_2034238666 == null)
                                        {
                                            __signature_Annotated_2034238666 = global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding.BindJSFunction("DoesNotExist", null, [global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Discard, global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Object, global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Int52, global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.BigInt64, global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Action(), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Function(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Int32), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Span(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Byte), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.ArraySegment(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Byte), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Object), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Array(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Object), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.DateTime, global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.DateTimeOffset, global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.DateTime), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.DateTimeOffset), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Int52), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.BigInt64), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.ArraySegment(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Single)]);
                                        }

                                        {
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_exception_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_return_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a1_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a2_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a3_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a4_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a5_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a6_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a7_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a8_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a9_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a10_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a11_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a12_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a13_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a14_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a15_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a16_native;
                                            // Setup - Perform required setup.
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out ____arg_return_native);
                                            ____arg_return_native.Initialize();
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out ____arg_exception_native);
                                            ____arg_exception_native.Initialize();
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a16_native);
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a15_native);
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a14_native);
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a13_native);
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a12_native);
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a11_native);
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a10_native);
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a9_native);
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a8_native);
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a7_native);
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a6_native);
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a5_native);
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a4_native);
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a3_native);
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a2_native);
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a1_native);
                                            // Marshal - Convert managed data to native data.
                                            __a16_native.ToJS(a16);
                                            __a11_native.ToJS(a11);
                                            __a10_native.ToJS(a10);
                                            __a9_native.ToJS(a9);
                                            __a7_native.ToJS(a7);
                                            __a6_native.ToJS(a6);
                                            __a3_native.ToJSBig(a3);
                                            __a2_native.ToJS(a2);
                                            __a1_native.ToJS(a1);
                                            {
                                                // PinnedMarshal - Convert managed data to native data that requires the managed data to be pinned.
                                                __a15_native.ToJS(a15, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, long __task_result) =>
                                                {
                                                    __task_result_arg.ToJSBig(__task_result);
                                                });
                                                __a14_native.ToJS(a14, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, long __task_result) =>
                                                {
                                                    __task_result_arg.ToJS(__task_result);
                                                });
                                                __a13_native.ToJS(a13, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, global::System.DateTimeOffset __task_result) =>
                                                {
                                                    __task_result_arg.ToJS(__task_result);
                                                });
                                                __a12_native.ToJS(a12, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, global::System.DateTime __task_result) =>
                                                {
                                                    __task_result_arg.ToJS(__task_result);
                                                });
                                                __a8_native.ToJS(a8, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, object __task_result) =>
                                                {
                                                    __task_result_arg.ToJS(__task_result);
                                                });
                                                __a5_native.ToJS(a5, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __delegate_arg_arg1, int __delegate_arg1) =>
                                                {
                                                    __delegate_arg_arg1.ToJS(__delegate_arg1);
                                                });
                                                __a4_native.ToJS(a4);
                                                __InvokeJSFunction(____arg_exception_native, ____arg_return_native, __a1_native, __a2_native, __a3_native, __a4_native, __a5_native, __a6_native, __a7_native, __a8_native, __a9_native, __a10_native, __a11_native, __a12_native, __a13_native, __a14_native, __a15_native, __a16_native);
                                            }
                                        }

                                        [global::System.Diagnostics.DebuggerNonUserCode]
                                        void __InvokeJSFunction(global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_exception_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_return_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a1_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a2_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a3_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a4_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a5_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a6_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a7_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a8_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a9_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a10_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a11_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a12_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a13_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a14_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a15_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a16_native)
                                        {
                                            global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding.InvokeJS(__signature_Annotated_2034238666, [____arg_exception_native, ____arg_return_native, __a1_native, __a2_native, __a3_native, __a4_native, __a5_native, __a6_native, __a7_native, __a8_native, __a9_native, __a10_native, __a11_native, __a12_native, __a13_native, __a14_native, __a15_native, __a16_native]);
                                        }
                                    }
                                }

                                static global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding __signature_Annotated_2034238666;
                            }

                            """.ReplaceLineEndings("\r\n"), Encoding.UTF8, SourceHashAlgorithm.Sha256)),
                        (typeof(Microsoft.Interop.JavaScript.JSExportGenerator),
                        "JSExports.g.cs",
                        SourceText.From("""
                            // <auto-generated/>
                            namespace System.Runtime.InteropServices.JavaScript
                            {
                                [global::System.Runtime.CompilerServices.CompilerGeneratedAttribute]
                                class __GeneratedInitializer
                                {
                                    [global::System.ThreadStaticAttribute]
                                    static bool initialized;
                                    [global::System.Runtime.CompilerServices.ModuleInitializerAttribute, global::System.Diagnostics.CodeAnalysis.DynamicDependencyAttribute(global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods | global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.NonPublicMethods, "System.Runtime.InteropServices.JavaScript.__GeneratedInitializer", "TestProject")]
                                    static internal void __TrimmingPreserve_()
                                    {
                                    }

                                    [global::System.Diagnostics.CodeAnalysis.DynamicDependencyAttribute("__Wrapper_AnnotatedExport_2034238666", "Basic", "TestProject")]
                                    static void __Register_()
                                    {
                                        if (initialized || global::System.Runtime.InteropServices.RuntimeInformation.OSArchitecture is not (global::System.Runtime.InteropServices.Architecture.Wasm or global::System.Runtime.InteropServices.Architecture.Wasm64))
                                            return;
                                        initialized = true;
                                        global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding.BindManagedFunction("[TestProject]Basic:AnnotatedExport", 2034238666, [global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Discard, global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Object, global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Int52, global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.BigInt64, global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Action(), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Function(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Int32), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Span(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Byte), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.ArraySegment(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Byte), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Object), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Array(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Object), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.DateTime, global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.DateTimeOffset, global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.DateTime), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.DateTimeOffset), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Int52), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.BigInt64), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.ArraySegment(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Single)]);
                                    }
                                }
                            }
                            partial class Basic
                            {
                                [global::System.Diagnostics.DebuggerNonUserCode]
                                internal static unsafe void __Wrapper_AnnotatedExport_2034238666(global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument* __arguments_buffer)
                                {
                                    unsafe
                                    {
                                        __Stub(__arguments_buffer[2], __arguments_buffer[3], __arguments_buffer[4], __arguments_buffer[5], __arguments_buffer[6], __arguments_buffer[7], __arguments_buffer[8], __arguments_buffer[9], __arguments_buffer[10], __arguments_buffer[11], __arguments_buffer[12], __arguments_buffer[13], __arguments_buffer[14], __arguments_buffer[15], __arguments_buffer[16], __arguments_buffer[17], __arguments_buffer);
                                        [global::System.Diagnostics.DebuggerNonUserCode]
                                        void __Stub(global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a1_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a2_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a3_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a4_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a5_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a6_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a7_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a8_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a9_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a10_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a11_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a12_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a13_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a14_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a15_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a16_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument* ____arg_exception_native__param)
                                        {
                                            object a1 = default;
                                            long a2 = default;
                                            long a3 = default;
                                            global::System.Action a4 = default;
                                            global::System.Func<int> a5 = default;
                                            global::System.Span<byte> a6 = default;
                                            global::System.ArraySegment<byte> a7 = default;
                                            global::System.Threading.Tasks.Task<object> a8 = default;
                                            object[] a9 = default;
                                            global::System.DateTime a10 = default;
                                            global::System.DateTimeOffset a11 = default;
                                            global::System.Threading.Tasks.Task<global::System.DateTime> a12 = default;
                                            global::System.Threading.Tasks.Task<global::System.DateTimeOffset> a13 = default;
                                            global::System.Threading.Tasks.Task<long> a14 = default;
                                            global::System.Threading.Tasks.Task<long> a15 = default;
                                            global::System.ArraySegment<float> a16 = default;
                                            ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_exception_native = ref *____arg_exception_native__param;
                                            try
                                            {
                                                // UnmarshalCapture - Capture the native data into marshaller instances in case conversion to managed data throws an exception.
                                                __a16_native.ToManaged(out a16);
                                                __a11_native.ToManaged(out a11);
                                                __a10_native.ToManaged(out a10);
                                                __a9_native.ToManaged(out a9);
                                                __a7_native.ToManaged(out a7);
                                                __a6_native.ToManaged(out a6);
                                                __a3_native.ToManagedBig(out a3);
                                                __a2_native.ToManaged(out a2);
                                                __a1_native.ToManaged(out a1);
                                                // Unmarshal - Convert native data to managed data.
                                                __a15_native.ToManaged(out a15, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, out long __task_result) =>
                                                {
                                                    __task_result_arg.ToManagedBig(out __task_result);
                                                });
                                                __a14_native.ToManaged(out a14, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, out long __task_result) =>
                                                {
                                                    __task_result_arg.ToManaged(out __task_result);
                                                });
                                                __a13_native.ToManaged(out a13, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, out global::System.DateTimeOffset __task_result) =>
                                                {
                                                    __task_result_arg.ToManaged(out __task_result);
                                                });
                                                __a12_native.ToManaged(out a12, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, out global::System.DateTime __task_result) =>
                                                {
                                                    __task_result_arg.ToManaged(out __task_result);
                                                });
                                                __a8_native.ToManaged(out a8, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, out object __task_result) =>
                                                {
                                                    __task_result_arg.ToManaged(out __task_result);
                                                });
                                                __a5_native.ToManaged(out a5, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __delegate_arg_arg1, out int __delegate_arg1) =>
                                                {
                                                    __delegate_arg_arg1.ToManaged(out __delegate_arg1);
                                                });
                                                __a4_native.ToManaged(out a4);
                                                global::Basic.AnnotatedExport(a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, a12, a13, a14, a15, a16);
                                            }
                                            catch (global::System.Exception __arg_exception)
                                            {
                                                ____arg_exception_native.ToJS(__arg_exception);
                                            }
                                        }
                                    }
                                }
                            }

                            """.ReplaceLineEndings("\r\n"), Encoding.UTF8, SourceHashAlgorithm.Sha256)),
                    }
                },
            };

            await test.RunAsync();
        }

        [Fact]
        public async Task ValidateGeneratedSourceOutput_Return()
        {
            var test = new Test()
            {
                TestState =
                {
                    Sources = { CodeSnippets.DefaultReturnMarshaler("System.Threading.Tasks.Task<int>") },
                    GeneratedSources =
                    {
                        (typeof(Microsoft.Interop.JavaScript.JSImportGenerator),
                        "JSImports.g.cs",
                        SourceText.From("""
                            // <auto-generated/>
                            partial class Basic
                            {
                                [global::System.Diagnostics.DebuggerNonUserCode]
                                [global::System.Runtime.Versioning.SupportedOSPlatform("browser")]
                                public static partial global::System.Threading.Tasks.Task<int> Import1()
                                {
                                    unsafe
                                    {
                                        if (__signature_Import1_622134597 == null)
                                        {
                                            __signature_Import1_622134597 = global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding.BindJSFunction("DoesNotExist", null, [global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Int32)]);
                                        }

                                        {
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_exception_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_return_native;
                                            global::System.Threading.Tasks.Task<int> __retVal;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __retVal_native;
                                            // Setup - Perform required setup.
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out ____arg_return_native);
                                            ____arg_return_native.Initialize();
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out ____arg_exception_native);
                                            ____arg_exception_native.Initialize();
                                            {
                                                __retVal_native = __InvokeJSFunction(____arg_exception_native, ____arg_return_native);
                                            }
                                            // UnmarshalCapture - Capture the native data into marshaller instances in case conversion to managed data throws an exception.
                                            __retVal_native.ToManaged(out __retVal, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, out int __task_result) =>
                                            {
                                                __task_result_arg.ToManaged(out __task_result);
                                            });
                                            return __retVal;
                                        }

                                        [global::System.Diagnostics.DebuggerNonUserCode]
                                        global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __InvokeJSFunction(global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_exception_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_return_native)
                                        {
                                            global::System.Span<global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument> __arguments_buffer = [____arg_exception_native, ____arg_return_native];
                                            global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding.InvokeJS(__signature_Import1_622134597, __arguments_buffer);
                                            return __arguments_buffer[1];
                                        }
                                    }
                                }

                                static global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding __signature_Import1_622134597;
                            }

                            """.ReplaceLineEndings("\r\n"), Encoding.UTF8, SourceHashAlgorithm.Sha256)),
                        (typeof(Microsoft.Interop.JavaScript.JSExportGenerator),
                        "JSExports.g.cs",
                        SourceText.From("""
                            // <auto-generated/>
                            namespace System.Runtime.InteropServices.JavaScript
                            {
                                [global::System.Runtime.CompilerServices.CompilerGeneratedAttribute]
                                class __GeneratedInitializer
                                {
                                    [global::System.ThreadStaticAttribute]
                                    static bool initialized;
                                    [global::System.Runtime.CompilerServices.ModuleInitializerAttribute, global::System.Diagnostics.CodeAnalysis.DynamicDependencyAttribute(global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods | global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.NonPublicMethods, "System.Runtime.InteropServices.JavaScript.__GeneratedInitializer", "TestProject")]
                                    static internal void __TrimmingPreserve_()
                                    {
                                    }

                                    [global::System.Diagnostics.CodeAnalysis.DynamicDependencyAttribute("__Wrapper_Export1_622134597", "Basic", "TestProject")]
                                    static void __Register_()
                                    {
                                        if (initialized || global::System.Runtime.InteropServices.RuntimeInformation.OSArchitecture is not (global::System.Runtime.InteropServices.Architecture.Wasm or global::System.Runtime.InteropServices.Architecture.Wasm64))
                                            return;
                                        initialized = true;
                                        global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding.BindManagedFunction("[TestProject]Basic:Export1", 622134597, [global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Int32)]);
                                    }
                                }
                            }
                            partial class Basic
                            {
                                [global::System.Diagnostics.DebuggerNonUserCode]
                                internal static unsafe void __Wrapper_Export1_622134597(global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument* __arguments_buffer)
                                {
                                    unsafe
                                    {
                                        __Stub(__arguments_buffer, __arguments_buffer + 1);
                                        [global::System.Diagnostics.DebuggerNonUserCode]
                                        void __Stub(global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument* ____arg_exception_native__param, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument* __invokeRetValUnmanaged__param)
                                        {
                                            ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_exception_native = ref *____arg_exception_native__param;
                                            ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __invokeRetValUnmanaged = ref *__invokeRetValUnmanaged__param;
                                            global::System.Threading.Tasks.Task<int> __invokeRetVal = default;
                                            try
                                            {
                                                __invokeRetVal = global::Basic.Export1();
                                                // Marshal - Convert managed data to native data.
                                                __invokeRetValUnmanaged.ToJS(__invokeRetVal, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, int __task_result) =>
                                                {
                                                    __task_result_arg.ToJS(__task_result);
                                                });
                                            }
                                            catch (global::System.Exception __arg_exception)
                                            {
                                                ____arg_exception_native.ToJS(__arg_exception);
                                            }
                                        }
                                    }
                                }
                            }

                            """.ReplaceLineEndings("\r\n"), Encoding.UTF8, SourceHashAlgorithm.Sha256)),
                    }
                },
            };

            await test.RunAsync();
        }

        [Fact]
        public async Task ValidateGeneratedSourceOutput_Nullables()
        {
            var test = new Test()
            {
                TestState =
                {
                    Sources = { CodeSnippets.NullableOutput },
                    GeneratedSources =
                    {
                        (typeof(Microsoft.Interop.JavaScript.JSImportGenerator),
                        "JSImports.g.cs",
                        SourceText.From("""
                            // <auto-generated/>
                            partial class Basic
                            {
                                [global::System.Diagnostics.DebuggerNonUserCode]
                                [global::System.Runtime.Versioning.SupportedOSPlatform("browser")]
                                public static partial long? Import1(int? a1, long? a2, global::System.DateTime? a3, char? a4)
                                {
                                    unsafe
                                    {
                                        if (__signature_Import1_1477641220 == null)
                                        {
                                            __signature_Import1_1477641220 = global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding.BindJSFunction("DoesNotExist", null, [global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Nullable(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.BigInt64), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Nullable(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Int32), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Nullable(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Int52), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Nullable(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.DateTime), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Nullable(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Char)]);
                                        }

                                        {
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_exception_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_return_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a1_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a2_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a3_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a4_native;
                                            long? __retVal;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __retVal_native;
                                            // Setup - Perform required setup.
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out ____arg_return_native);
                                            ____arg_return_native.Initialize();
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out ____arg_exception_native);
                                            ____arg_exception_native.Initialize();
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a4_native);
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a3_native);
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a2_native);
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a1_native);
                                            // Marshal - Convert managed data to native data.
                                            __a4_native.ToJS(a4);
                                            __a3_native.ToJS(a3);
                                            __a2_native.ToJS(a2);
                                            __a1_native.ToJS(a1);
                                            {
                                                __retVal_native = __InvokeJSFunction(____arg_exception_native, ____arg_return_native, __a1_native, __a2_native, __a3_native, __a4_native);
                                            }
                                            // UnmarshalCapture - Capture the native data into marshaller instances in case conversion to managed data throws an exception.
                                            __retVal_native.ToManagedBig(out __retVal);
                                            return __retVal;
                                        }

                                        [global::System.Diagnostics.DebuggerNonUserCode]
                                        global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __InvokeJSFunction(global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_exception_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_return_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a1_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a2_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a3_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a4_native)
                                        {
                                            global::System.Span<global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument> __arguments_buffer = [____arg_exception_native, ____arg_return_native, __a1_native, __a2_native, __a3_native, __a4_native];
                                            global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding.InvokeJS(__signature_Import1_1477641220, __arguments_buffer);
                                            return __arguments_buffer[1];
                                        }
                                    }
                                }

                                static global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding __signature_Import1_1477641220;
                            }

                            """.ReplaceLineEndings("\r\n"), Encoding.UTF8, SourceHashAlgorithm.Sha256)),
                        (typeof(Microsoft.Interop.JavaScript.JSExportGenerator),
                        "JSExports.g.cs",
                        SourceText.From("""
                            // <auto-generated/>
                            namespace System.Runtime.InteropServices.JavaScript
                            {
                                [global::System.Runtime.CompilerServices.CompilerGeneratedAttribute]
                                class __GeneratedInitializer
                                {
                                    [global::System.ThreadStaticAttribute]
                                    static bool initialized;
                                    [global::System.Runtime.CompilerServices.ModuleInitializerAttribute, global::System.Diagnostics.CodeAnalysis.DynamicDependencyAttribute(global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods | global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.NonPublicMethods, "System.Runtime.InteropServices.JavaScript.__GeneratedInitializer", "TestProject")]
                                    static internal void __TrimmingPreserve_()
                                    {
                                    }

                                    [global::System.Diagnostics.CodeAnalysis.DynamicDependencyAttribute("__Wrapper_Export1_1100963738", "Basic", "TestProject")]
                                    static void __Register_()
                                    {
                                        if (initialized || global::System.Runtime.InteropServices.RuntimeInformation.OSArchitecture is not (global::System.Runtime.InteropServices.Architecture.Wasm or global::System.Runtime.InteropServices.Architecture.Wasm64))
                                            return;
                                        initialized = true;
                                        global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding.BindManagedFunction("[TestProject]Basic:Export1", 1100963738, [global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Nullable(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Double), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Nullable(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Boolean), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Nullable(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.BigInt64), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Nullable(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.DateTimeOffset)]);
                                    }
                                }
                            }
                            partial class Basic
                            {
                                [global::System.Diagnostics.DebuggerNonUserCode]
                                internal static unsafe void __Wrapper_Export1_1100963738(global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument* __arguments_buffer)
                                {
                                    unsafe
                                    {
                                        __Stub(__arguments_buffer[2], __arguments_buffer[3], __arguments_buffer[4], __arguments_buffer, __arguments_buffer + 1);
                                        [global::System.Diagnostics.DebuggerNonUserCode]
                                        void __Stub(global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a1_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a2_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a3_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument* ____arg_exception_native__param, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument* __invokeRetValUnmanaged__param)
                                        {
                                            bool? a1 = default;
                                            long? a2 = default;
                                            global::System.DateTimeOffset? a3 = default;
                                            ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_exception_native = ref *____arg_exception_native__param;
                                            ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __invokeRetValUnmanaged = ref *__invokeRetValUnmanaged__param;
                                            double? __invokeRetVal = default;
                                            try
                                            {
                                                // UnmarshalCapture - Capture the native data into marshaller instances in case conversion to managed data throws an exception.
                                                __a3_native.ToManaged(out a3);
                                                __a2_native.ToManagedBig(out a2);
                                                __a1_native.ToManaged(out a1);
                                                __invokeRetVal = global::Basic.Export1(a1, a2, a3);
                                                // Marshal - Convert managed data to native data.
                                                __invokeRetValUnmanaged.ToJS(__invokeRetVal);
                                            }
                                            catch (global::System.Exception __arg_exception)
                                            {
                                                ____arg_exception_native.ToJS(__arg_exception);
                                            }
                                        }
                                    }
                                }
                            }

                            """.ReplaceLineEndings("\r\n"), Encoding.UTF8, SourceHashAlgorithm.Sha256)),
                    }
                },
            };

            await test.RunAsync();
        }

        [Fact]
        public async Task ValidateGeneratedSourceOutput_NestedTypes()
        {
            var test = new Test()
            {
                TestState =
                {
                    Sources = { CodeSnippets.NestedTaskAndDelegateOutput },
                    GeneratedSources =
                    {
                        (typeof(Microsoft.Interop.JavaScript.JSImportGenerator),
                        "JSImports.g.cs",
                        SourceText.From("""
                            // <auto-generated/>
                            partial class Basic
                            {
                                [global::System.Diagnostics.DebuggerNonUserCode]
                                [global::System.Runtime.Versioning.SupportedOSPlatform("browser")]
                                public static partial global::System.Threading.Tasks.Task<global::System.Action<int>> Import1(global::System.Func<global::System.Threading.Tasks.Task<int>> a1)
                                {
                                    unsafe
                                    {
                                        if (__signature_Import1_1856634243 == null)
                                        {
                                            __signature_Import1_1856634243 = global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding.BindJSFunction("DoesNotExist", null, [global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Action(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Int32)), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Function(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Int32))]);
                                        }

                                        {
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_exception_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_return_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a1_native;
                                            global::System.Threading.Tasks.Task<global::System.Action<int>> __retVal;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __retVal_native;
                                            // Setup - Perform required setup.
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out ____arg_return_native);
                                            ____arg_return_native.Initialize();
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out ____arg_exception_native);
                                            ____arg_exception_native.Initialize();
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a1_native);
                                            {
                                                // PinnedMarshal - Convert managed data to native data that requires the managed data to be pinned.
                                                __a1_native.ToJS(a1, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __delegate_arg_arg1, global::System.Threading.Tasks.Task<int> __delegate_arg1) =>
                                                {
                                                    __delegate_arg_arg1.ToJS(__delegate_arg1, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg_1, int __task_result_1) =>
                                                    {
                                                        __task_result_arg_1.ToJS(__task_result_1);
                                                    });
                                                });
                                                __retVal_native = __InvokeJSFunction(____arg_exception_native, ____arg_return_native, __a1_native);
                                            }
                                            // UnmarshalCapture - Capture the native data into marshaller instances in case conversion to managed data throws an exception.
                                            __retVal_native.ToManaged(out __retVal, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, out global::System.Action<int> __task_result) =>
                                            {
                                                __task_result_arg.ToManaged(out __task_result, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __delegate_arg_arg1_1, int __delegate_arg1_1) =>
                                                {
                                                    __delegate_arg_arg1_1.ToJS(__delegate_arg1_1);
                                                });
                                            });
                                            return __retVal;
                                        }

                                        [global::System.Diagnostics.DebuggerNonUserCode]
                                        global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __InvokeJSFunction(global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_exception_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_return_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a1_native)
                                        {
                                            global::System.Span<global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument> __arguments_buffer = [____arg_exception_native, ____arg_return_native, __a1_native];
                                            global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding.InvokeJS(__signature_Import1_1856634243, __arguments_buffer);
                                            return __arguments_buffer[1];
                                        }
                                    }
                                }

                                static global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding __signature_Import1_1856634243;
                            }

                            """.ReplaceLineEndings("\r\n"), Encoding.UTF8, SourceHashAlgorithm.Sha256)),
                        (typeof(Microsoft.Interop.JavaScript.JSExportGenerator),
                        "JSExports.g.cs",
                        SourceText.From("""
                            // <auto-generated/>
                            namespace System.Runtime.InteropServices.JavaScript
                            {
                                [global::System.Runtime.CompilerServices.CompilerGeneratedAttribute]
                                class __GeneratedInitializer
                                {
                                    [global::System.ThreadStaticAttribute]
                                    static bool initialized;
                                    [global::System.Runtime.CompilerServices.ModuleInitializerAttribute, global::System.Diagnostics.CodeAnalysis.DynamicDependencyAttribute(global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods | global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.NonPublicMethods, "System.Runtime.InteropServices.JavaScript.__GeneratedInitializer", "TestProject")]
                                    static internal void __TrimmingPreserve_()
                                    {
                                    }

                                    [global::System.Diagnostics.CodeAnalysis.DynamicDependencyAttribute("__Wrapper_Export1_1529018147", "Basic", "TestProject")]
                                    static void __Register_()
                                    {
                                        if (initialized || global::System.Runtime.InteropServices.RuntimeInformation.OSArchitecture is not (global::System.Runtime.InteropServices.Architecture.Wasm or global::System.Runtime.InteropServices.Architecture.Wasm64))
                                            return;
                                        initialized = true;
                                        global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding.BindManagedFunction("[TestProject]Basic:Export1", 1529018147, [global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Array(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Int32)), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Action(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.String))]);
                                    }
                                }
                            }
                            partial class Basic
                            {
                                [global::System.Diagnostics.DebuggerNonUserCode]
                                internal static unsafe void __Wrapper_Export1_1529018147(global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument* __arguments_buffer)
                                {
                                    unsafe
                                    {
                                        __Stub(__arguments_buffer[2], __arguments_buffer, __arguments_buffer + 1);
                                        [global::System.Diagnostics.DebuggerNonUserCode]
                                        void __Stub(global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a1_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument* ____arg_exception_native__param, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument* __invokeRetValUnmanaged__param)
                                        {
                                            global::System.Action<global::System.Threading.Tasks.Task<string>> a1 = default;
                                            ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_exception_native = ref *____arg_exception_native__param;
                                            ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __invokeRetValUnmanaged = ref *__invokeRetValUnmanaged__param;
                                            global::System.Threading.Tasks.Task<int[]> __invokeRetVal = default;
                                            try
                                            {
                                                // Unmarshal - Convert native data to managed data.
                                                __a1_native.ToManaged(out a1, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __delegate_arg_arg1, global::System.Threading.Tasks.Task<string> __delegate_arg1) =>
                                                {
                                                    __delegate_arg_arg1.ToJS(__delegate_arg1, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg_1, string __task_result_1) =>
                                                    {
                                                        __task_result_arg_1.ToJS(__task_result_1);
                                                    });
                                                });
                                                __invokeRetVal = global::Basic.Export1(a1);
                                                // Marshal - Convert managed data to native data.
                                                __invokeRetValUnmanaged.ToJS(__invokeRetVal, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, int[] __task_result) =>
                                                {
                                                    __task_result_arg.ToJS(__task_result);
                                                });
                                            }
                                            catch (global::System.Exception __arg_exception)
                                            {
                                                ____arg_exception_native.ToJS(__arg_exception);
                                            }
                                        }
                                    }
                                }
                            }

                            """.ReplaceLineEndings("\r\n"), Encoding.UTF8, SourceHashAlgorithm.Sha256)),
                    }
                },
            };

            await test.RunAsync();
        }

        [Fact]
        public async Task ValidateGeneratedSourceOutput_ComposedNestedTypes()
        {
            var test = new Test()
            {
                TestState =
                {
                    Sources = { CodeSnippets.ComposedNestedTypesOutput },
                    GeneratedSources =
                    {
                        (typeof(Microsoft.Interop.JavaScript.JSImportGenerator),
                        "JSImports.g.cs",
                        SourceText.From("""
                            // <auto-generated/>
                            partial class Basic
                            {
                                [global::System.Diagnostics.DebuggerNonUserCode]
                                [global::System.Runtime.Versioning.SupportedOSPlatform("browser")]
                                public static partial global::System.Threading.Tasks.Task<global::System.Func<global::System.Threading.Tasks.Task<int>>> Import1(global::System.Threading.Tasks.Task<global::System.Func<global::System.Threading.Tasks.Task<int>>> a1)
                                {
                                    unsafe
                                    {
                                        if (__signature_Import1_1420680187 == null)
                                        {
                                            __signature_Import1_1420680187 = global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding.BindJSFunction("DoesNotExist", null, [global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Function(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Int32))), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Function(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Int32)))]);
                                        }

                                        {
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_exception_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_return_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a1_native;
                                            global::System.Threading.Tasks.Task<global::System.Func<global::System.Threading.Tasks.Task<int>>> __retVal;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __retVal_native;
                                            // Setup - Perform required setup.
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out ____arg_return_native);
                                            ____arg_return_native.Initialize();
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out ____arg_exception_native);
                                            ____arg_exception_native.Initialize();
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a1_native);
                                            {
                                                // PinnedMarshal - Convert managed data to native data that requires the managed data to be pinned.
                                                __a1_native.ToJS(a1, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, global::System.Func<global::System.Threading.Tasks.Task<int>> __task_result) =>
                                                {
                                                    __task_result_arg.ToJS(__task_result, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __delegate_arg_arg1_1, global::System.Threading.Tasks.Task<int> __delegate_arg1_1) =>
                                                    {
                                                        __delegate_arg_arg1_1.ToJS(__delegate_arg1_1, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg_2, int __task_result_2) =>
                                                        {
                                                            __task_result_arg_2.ToJS(__task_result_2);
                                                        });
                                                    });
                                                });
                                                __retVal_native = __InvokeJSFunction(____arg_exception_native, ____arg_return_native, __a1_native);
                                            }
                                            // UnmarshalCapture - Capture the native data into marshaller instances in case conversion to managed data throws an exception.
                                            __retVal_native.ToManaged(out __retVal, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, out global::System.Func<global::System.Threading.Tasks.Task<int>> __task_result) =>
                                            {
                                                __task_result_arg.ToManaged(out __task_result, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __delegate_arg_arg1_1, out global::System.Threading.Tasks.Task<int> __delegate_arg1_1) =>
                                                {
                                                    __delegate_arg_arg1_1.ToManaged(out __delegate_arg1_1, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg_2, out int __task_result_2) =>
                                                    {
                                                        __task_result_arg_2.ToManaged(out __task_result_2);
                                                    });
                                                });
                                            });
                                            return __retVal;
                                        }

                                        [global::System.Diagnostics.DebuggerNonUserCode]
                                        global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __InvokeJSFunction(global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_exception_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_return_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a1_native)
                                        {
                                            global::System.Span<global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument> __arguments_buffer = [____arg_exception_native, ____arg_return_native, __a1_native];
                                            global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding.InvokeJS(__signature_Import1_1420680187, __arguments_buffer);
                                            return __arguments_buffer[1];
                                        }
                                    }
                                }

                                static global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding __signature_Import1_1420680187;
                            }

                            """.ReplaceLineEndings("\r\n"), Encoding.UTF8, SourceHashAlgorithm.Sha256)),
                        (typeof(Microsoft.Interop.JavaScript.JSExportGenerator),
                        "JSExports.g.cs",
                        SourceText.From("""
                            // <auto-generated/>
                            namespace System.Runtime.InteropServices.JavaScript
                            {
                                [global::System.Runtime.CompilerServices.CompilerGeneratedAttribute]
                                class __GeneratedInitializer
                                {
                                    [global::System.ThreadStaticAttribute]
                                    static bool initialized;
                                    [global::System.Runtime.CompilerServices.ModuleInitializerAttribute, global::System.Diagnostics.CodeAnalysis.DynamicDependencyAttribute(global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods | global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.NonPublicMethods, "System.Runtime.InteropServices.JavaScript.__GeneratedInitializer", "TestProject")]
                                    static internal void __TrimmingPreserve_()
                                    {
                                    }

                                    [global::System.Diagnostics.CodeAnalysis.DynamicDependencyAttribute("__Wrapper_Export1_1420680187", "Basic", "TestProject")]
                                    static void __Register_()
                                    {
                                        if (initialized || global::System.Runtime.InteropServices.RuntimeInformation.OSArchitecture is not (global::System.Runtime.InteropServices.Architecture.Wasm or global::System.Runtime.InteropServices.Architecture.Wasm64))
                                            return;
                                        initialized = true;
                                        global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding.BindManagedFunction("[TestProject]Basic:Export1", 1420680187, [global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Function(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Int32))), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Function(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Int32)))]);
                                    }
                                }
                            }
                            partial class Basic
                            {
                                [global::System.Diagnostics.DebuggerNonUserCode]
                                internal static unsafe void __Wrapper_Export1_1420680187(global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument* __arguments_buffer)
                                {
                                    unsafe
                                    {
                                        __Stub(__arguments_buffer[2], __arguments_buffer, __arguments_buffer + 1);
                                        [global::System.Diagnostics.DebuggerNonUserCode]
                                        void __Stub(global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a1_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument* ____arg_exception_native__param, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument* __invokeRetValUnmanaged__param)
                                        {
                                            global::System.Threading.Tasks.Task<global::System.Func<global::System.Threading.Tasks.Task<int>>> a1 = default;
                                            ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_exception_native = ref *____arg_exception_native__param;
                                            ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __invokeRetValUnmanaged = ref *__invokeRetValUnmanaged__param;
                                            global::System.Threading.Tasks.Task<global::System.Func<global::System.Threading.Tasks.Task<int>>> __invokeRetVal = default;
                                            try
                                            {
                                                // Unmarshal - Convert native data to managed data.
                                                __a1_native.ToManaged(out a1, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, out global::System.Func<global::System.Threading.Tasks.Task<int>> __task_result) =>
                                                {
                                                    __task_result_arg.ToManaged(out __task_result, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __delegate_arg_arg1_1, out global::System.Threading.Tasks.Task<int> __delegate_arg1_1) =>
                                                    {
                                                        __delegate_arg_arg1_1.ToManaged(out __delegate_arg1_1, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg_2, out int __task_result_2) =>
                                                        {
                                                            __task_result_arg_2.ToManaged(out __task_result_2);
                                                        });
                                                    });
                                                });
                                                __invokeRetVal = global::Basic.Export1(a1);
                                                // Marshal - Convert managed data to native data.
                                                __invokeRetValUnmanaged.ToJS(__invokeRetVal, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, global::System.Func<global::System.Threading.Tasks.Task<int>> __task_result) =>
                                                {
                                                    __task_result_arg.ToJS(__task_result, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __delegate_arg_arg1_1, global::System.Threading.Tasks.Task<int> __delegate_arg1_1) =>
                                                    {
                                                        __delegate_arg_arg1_1.ToJS(__delegate_arg1_1, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg_2, int __task_result_2) =>
                                                        {
                                                            __task_result_arg_2.ToJS(__task_result_2);
                                                        });
                                                    });
                                                });
                                            }
                                            catch (global::System.Exception __arg_exception)
                                            {
                                                ____arg_exception_native.ToJS(__arg_exception);
                                            }
                                        }
                                    }
                                }
                            }

                            """.ReplaceLineEndings("\r\n"), Encoding.UTF8, SourceHashAlgorithm.Sha256)),
                    }
                },
            };

            await test.RunAsync();
        }

        [Fact]
        public async Task ValidateGeneratedSourceOutput_NestedNullables()
        {
            var test = new Test()
            {
                TestState =
                {
                    Sources = { CodeSnippets.NestedNullableOutput },
                    GeneratedSources =
                    {
                        (typeof(Microsoft.Interop.JavaScript.JSImportGenerator),
                        "JSImports.g.cs",
                        SourceText.From("""
                            // <auto-generated/>
                            partial class Basic
                            {
                                [global::System.Diagnostics.DebuggerNonUserCode]
                                [global::System.Runtime.Versioning.SupportedOSPlatform("browser")]
                                public static partial global::System.Threading.Tasks.Task<long?> Import1(global::System.Func<long?, global::System.Threading.Tasks.Task<global::System.DateTime?>> a1)
                                {
                                    unsafe
                                    {
                                        if (__signature_Import1_1452128183 == null)
                                        {
                                            __signature_Import1_1452128183 = global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding.BindJSFunction("DoesNotExist", null, [global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Nullable(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.BigInt64)), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Function(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Nullable(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.BigInt64), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Nullable(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.DateTime)))]);
                                        }

                                        {
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_exception_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_return_native;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a1_native;
                                            global::System.Threading.Tasks.Task<long?> __retVal;
                                            global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __retVal_native;
                                            // Setup - Perform required setup.
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out ____arg_return_native);
                                            ____arg_return_native.Initialize();
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out ____arg_exception_native);
                                            ____arg_exception_native.Initialize();
                                            global::System.Runtime.CompilerServices.Unsafe.SkipInit(out __a1_native);
                                            {
                                                // PinnedMarshal - Convert managed data to native data that requires the managed data to be pinned.
                                                __a1_native.ToJS(a1, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __delegate_arg_arg1, out long? __delegate_arg1) =>
                                                {
                                                    __delegate_arg_arg1.ToManagedBig(out __delegate_arg1);
                                                }, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __delegate_arg_arg2, global::System.Threading.Tasks.Task<global::System.DateTime?> __delegate_arg2) =>
                                                {
                                                    __delegate_arg_arg2.ToJS(__delegate_arg2, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg_1, global::System.DateTime? __task_result_1) =>
                                                    {
                                                        __task_result_arg_1.ToJS(__task_result_1);
                                                    });
                                                });
                                                __retVal_native = __InvokeJSFunction(____arg_exception_native, ____arg_return_native, __a1_native);
                                            }
                                            // UnmarshalCapture - Capture the native data into marshaller instances in case conversion to managed data throws an exception.
                                            __retVal_native.ToManaged(out __retVal, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, out long? __task_result) =>
                                            {
                                                __task_result_arg.ToManagedBig(out __task_result);
                                            });
                                            return __retVal;
                                        }

                                        [global::System.Diagnostics.DebuggerNonUserCode]
                                        global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __InvokeJSFunction(global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_exception_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_return_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a1_native)
                                        {
                                            global::System.Span<global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument> __arguments_buffer = [____arg_exception_native, ____arg_return_native, __a1_native];
                                            global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding.InvokeJS(__signature_Import1_1452128183, __arguments_buffer);
                                            return __arguments_buffer[1];
                                        }
                                    }
                                }

                                static global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding __signature_Import1_1452128183;
                            }

                            """.ReplaceLineEndings("\r\n"), Encoding.UTF8, SourceHashAlgorithm.Sha256)),
                        (typeof(Microsoft.Interop.JavaScript.JSExportGenerator),
                        "JSExports.g.cs",
                        SourceText.From("""
                            // <auto-generated/>
                            namespace System.Runtime.InteropServices.JavaScript
                            {
                                [global::System.Runtime.CompilerServices.CompilerGeneratedAttribute]
                                class __GeneratedInitializer
                                {
                                    [global::System.ThreadStaticAttribute]
                                    static bool initialized;
                                    [global::System.Runtime.CompilerServices.ModuleInitializerAttribute, global::System.Diagnostics.CodeAnalysis.DynamicDependencyAttribute(global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods | global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.NonPublicMethods, "System.Runtime.InteropServices.JavaScript.__GeneratedInitializer", "TestProject")]
                                    static internal void __TrimmingPreserve_()
                                    {
                                    }

                                    [global::System.Diagnostics.CodeAnalysis.DynamicDependencyAttribute("__Wrapper_Export1_757095443", "Basic", "TestProject")]
                                    static void __Register_()
                                    {
                                        if (initialized || global::System.Runtime.InteropServices.RuntimeInformation.OSArchitecture is not (global::System.Runtime.InteropServices.Architecture.Wasm or global::System.Runtime.InteropServices.Architecture.Wasm64))
                                            return;
                                        initialized = true;
                                        global::System.Runtime.InteropServices.JavaScript.JSFunctionBinding.BindManagedFunction("[TestProject]Basic:Export1", 757095443, [global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Task(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Nullable(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Int32)), global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Action(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.Nullable(global::System.Runtime.InteropServices.JavaScript.JSMarshalerType.BigInt64))]);
                                    }
                                }
                            }
                            partial class Basic
                            {
                                [global::System.Diagnostics.DebuggerNonUserCode]
                                internal static unsafe void __Wrapper_Export1_757095443(global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument* __arguments_buffer)
                                {
                                    unsafe
                                    {
                                        __Stub(__arguments_buffer[2], __arguments_buffer, __arguments_buffer + 1);
                                        [global::System.Diagnostics.DebuggerNonUserCode]
                                        void __Stub(global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __a1_native, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument* ____arg_exception_native__param, global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument* __invokeRetValUnmanaged__param)
                                        {
                                            global::System.Action<long?> a1 = default;
                                            ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument ____arg_exception_native = ref *____arg_exception_native__param;
                                            ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __invokeRetValUnmanaged = ref *__invokeRetValUnmanaged__param;
                                            global::System.Threading.Tasks.Task<int?> __invokeRetVal = default;
                                            try
                                            {
                                                // Unmarshal - Convert native data to managed data.
                                                __a1_native.ToManaged(out a1, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __delegate_arg_arg1, long? __delegate_arg1) =>
                                                {
                                                    __delegate_arg_arg1.ToJSBig(__delegate_arg1);
                                                });
                                                __invokeRetVal = global::Basic.Export1(a1);
                                                // Marshal - Convert managed data to native data.
                                                __invokeRetValUnmanaged.ToJS(__invokeRetVal, static (ref global::System.Runtime.InteropServices.JavaScript.JSMarshalerArgument __task_result_arg, int? __task_result) =>
                                                {
                                                    __task_result_arg.ToJS(__task_result);
                                                });
                                            }
                                            catch (global::System.Exception __arg_exception)
                                            {
                                                ____arg_exception_native.ToJS(__arg_exception);
                                            }
                                        }
                                    }
                                }
                            }

                            """.ReplaceLineEndings("\r\n"), Encoding.UTF8, SourceHashAlgorithm.Sha256)),
                    }
                },
            };

            await test.RunAsync();
        }

        private sealed class Test : CSharpAnalyzerTest<EmptyDiagnosticAnalyzer, DefaultVerifier>
        {
            public Test()
            {
                ReferenceAssemblies = new ReferenceAssemblies(string.Empty);
                TestState.AdditionalReferences.AddRange(SourceGenerators.Tests.LiveReferencePack.GetMetadataReferences());
            }

            protected override IEnumerable<Type> GetSourceGenerators()
                => [typeof(Microsoft.Interop.JavaScript.JSImportGenerator), typeof(Microsoft.Interop.JavaScript.JSExportGenerator)];
        }
    }
}
