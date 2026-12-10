// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using SourceGenerators.Tests;
using Xunit;

namespace Microsoft.Extensions.Logging.Generators.Tests
{
    public class LoggerMessageGeneratorEmitterTests
    {
        [Fact]
        public async Task TestEmitter()
        {
            // The functionality of the resulting code is tested via LoggerMessageGeneratedCodeTests.cs
            string[] sources = Directory.GetFiles("TestClasses");
            foreach (var src in sources)
            {
                var testSourceCode = File.ReadAllText(src);

                var (d, r) = await RoslynTestUtils.RunGenerator(
                    new LoggerMessageGenerator(),
                    new[] { typeof(ILogger).Assembly, typeof(LoggerMessageAttribute).Assembly },
                    new[] { testSourceCode }).ConfigureAwait(false);

                Assert.True(src.Contains("WithDiagnostics") ? !d.IsEmpty : d.IsEmpty);
                Assert.Single(r);
            }
        }

        public static IEnumerable<object[]> ConditionalDeclarationTriviaData()
        {
            string[] sources =
            [
                """
                public static partial class LoggingMethodModifiers
                {
                    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Value {value}")]
                    public
                #if TRIVIA_BRANCH
                    static partial void Log(ILogger logger, int value);
                #else
                    static partial void Log(ILogger logger, int value);
                #endif
                }
                """,
                """
                public static partial class LoggingTargetTypeParameters<
                #if TRIVIA_BRANCH
                    T>
                #else
                    T>
                #endif
                {
                    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Value {value}")]
                    public static partial void Log(ILogger logger, int value);
                }
                """,
                """
                public partial class LoggingOuterTypeParameters<
                #if TRIVIA_BRANCH
                    T>
                #else
                    T>
                #endif
                {
                    public static partial class Logger
                    {
                        [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Value {value}")]
                        public static partial void Log(ILogger logger, int value);
                    }
                }
                """,
                """
                public partial class @class<
                #if TRIVIA_BRANCH
                    [Parameter] T, @event>
                #else
                    [Parameter] U, @return>
                #endif
                {
                    public static partial class Logger<
                #if TRIVIA_BRANCH
                        [Parameter] V, @struct>
                #else
                        [Parameter] W, @int>
                #endif
                    {
                        [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Value {value}")]
                        public /* modifier trivia */
                #if TRIVIA_BRANCH
                        static partial void Log(ILogger logger, int value);
                #else
                        static partial void Log(ILogger logger, long value);
                #endif
                    }
                }

                [System.AttributeUsage(System.AttributeTargets.GenericParameter)]
                public sealed class ParameterAttribute : System.Attribute { }
                """
            ];

            foreach (string source in sources)
            {
                yield return new object[] { source, true };
                yield return new object[] { source, false };
            }
        }

        [Theory]
        [MemberData(nameof(ConditionalDeclarationTriviaData))]
        public void ConditionalDeclarationTrivia_Compiles(string source, bool branchDefined)
        {
            source = (branchDefined ? "#define TRIVIA_BRANCH\n" : "") +
                "using Microsoft.Extensions.Logging;\n" + source;
            Compilation compilation = CompilationHelper.CreateCompilation(source);
            Assert.Empty(compilation.SyntaxTrees.Single().GetDiagnostics());

            var (diagnostics, generatedSources) = RoslynTestUtils.RunGenerator(compilation, new LoggerMessageGenerator());
            Assert.Empty(diagnostics);
            GeneratedSourceResult generatedSource = Assert.Single(generatedSources);
            compilation = compilation.AddSyntaxTrees(generatedSource.SyntaxTree);

            using var stream = new MemoryStream();
            Assert.Empty(compilation.Emit(stream).Diagnostics);
        }

        [Fact]
        public void OverloadsAcrossPartialDeclarations_Compiles()
        {
            string testSourceCode = @"
            using Microsoft.Extensions.Logging;

            namespace Microsoft.Extensions.Logging.Generators.Tests.TestClasses
            {
            internal static partial class TestWithOverloadsAcrossPartialDeclarations
            {
            [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = ""M1"")]
            internal static partial void Write(ILogger logger);
            }

            internal static partial class TestWithOverloadsAcrossPartialDeclarations
            {
            [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = ""M2 {value}"")]
            internal static partial void Write(ILogger logger, int value);
            }
            }";
            Compilation compilation = CompilationHelper.CreateCompilation(testSourceCode);
            Assert.Empty(compilation.SyntaxTrees.Single().GetDiagnostics());
            var (diagnostics, generatedSources) = RoslynTestUtils.RunGenerator(compilation, new LoggerMessageGenerator());
            Assert.Empty(diagnostics);
            GeneratedSourceResult generatedSource = Assert.Single(generatedSources);
            string generatedCode = generatedSource.SourceText.ToString();
            Assert.Contains("__WriteCallback", generatedCode);
            Assert.Contains("__Write1Callback", generatedCode);
            compilation = compilation.AddSyntaxTrees(generatedSource.SyntaxTree);
            using var stream = new MemoryStream();
            Assert.Empty(compilation.Emit(stream).Diagnostics);
        }

        [Fact]
        public void NumberedMethodNamesWithMixedLevels_Compiles()
        {
            // A second Write overload takes a dynamic log level, so it is renamed
            // to Write1, which would collide with the distinct Write1 method
            // that keeps its own name. The generated struct names must stay unique.
            string testSourceCode = @"
using Microsoft.Extensions.Logging;

namespace Microsoft.Extensions.Logging.Generators.Tests.TestClasses
{
    internal static partial class TestWithNumberedMethodNamesAcrossPartialDeclarations
    {
        [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = ""M1"")]
        internal static partial void Write(ILogger logger);
    }

    internal static partial class TestWithNumberedMethodNamesAcrossPartialDeclarations
    {
        [LoggerMessage(EventId = 2, Message = ""M2 {value}"")]
        internal static partial void Write(ILogger logger, LogLevel level, int value);

        [LoggerMessage(EventId = 3, Message = ""M3 {value}"")]
        internal static partial void Write1(ILogger logger, LogLevel level, int value);
    }
}";
            Compilation compilation = CompilationHelper.CreateCompilation(testSourceCode);
            Assert.Empty(compilation.SyntaxTrees.Single().GetDiagnostics());
            var (diagnostics, generatedSources) = RoslynTestUtils.RunGenerator(compilation, new LoggerMessageGenerator());
            Assert.Empty(diagnostics);
            GeneratedSourceResult generatedSource = Assert.Single(generatedSources);
            string generatedCode = generatedSource.SourceText.ToString();
            Assert.Contains("__WriteCallback", generatedCode);
            Assert.Contains("__Write1Struct", generatedCode);
            compilation = compilation.AddSyntaxTrees(generatedSource.SyntaxTree);
            using var stream = new MemoryStream();
            Assert.Empty(compilation.Emit(stream).Diagnostics);
        }

        [Fact]
        public async Task TestBaseline_TestWithSkipEnabledCheck_Success()
        {
            string testSourceCode = @"
namespace Microsoft.Extensions.Logging.Generators.Tests.TestClasses
{
    internal static partial class TestWithSkipEnabledCheck
    {
        [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = ""Message: When using SkipEnabledCheck, the generated code skips logger.IsEnabled(logLevel) check before calling log. To be used when consumer has already guarded logger method in an IsEnabled check."", SkipEnabledCheck = true)]
        public static partial void M0(ILogger logger);
    }
}";
            await VerifyAgainstBaselineUsingFile("TestWithSkipEnabledCheck.generated.txt", testSourceCode);
        }

        [Fact]
        public async Task TestBaseline_TestWithDefaultValues_Success()
        {
            string testSourceCode = @"
namespace Microsoft.Extensions.Logging.Generators.Tests.TestClasses
{
    internal static partial class TestWithDefaultValues
    {
        [LoggerMessage]
        public static partial void M0(ILogger logger, LogLevel level);
    }
}";
            await VerifyAgainstBaselineUsingFile("TestWithDefaultValues.generated.txt", testSourceCode);
        }

        [Theory]
        [InlineData("EventId = 0, Level = LogLevel.Error, Message = \"M0 {a1} {a2}\"")]
        [InlineData("eventId: 0, level: LogLevel.Error, message: \"M0 {a1} {a2}\"")]
        [InlineData("0, LogLevel.Error, \"M0 {a1} {a2}\"")]
        [InlineData("0, LogLevel.Error, \"M0 {a1} {a2}\", SkipEnabledCheck = false")]
        public async Task TestBaseline_TestWithTwoParams_Success(string argumentList)
        {
            string testSourceCode = $@"
namespace Microsoft.Extensions.Logging.Generators.Tests.TestClasses
{{
    internal static partial class TestWithTwoParams
    {{
        [LoggerMessage({argumentList})]
        public static partial void M0(ILogger logger, int a1, System.Collections.Generic.IEnumerable<int> a2);
    }}
}}";
            await VerifyAgainstBaselineUsingFile("TestWithTwoParams.generated.txt", testSourceCode);
        }

        [Fact]
        public async Task TestBaseline_TestWithMoreThan6Params_Success()
        {
            // TODO: Remove support for more than 6 arguments
            string testSourceCode = @"
namespace Microsoft.Extensions.Logging.Generators.Tests.TestClasses
{
    internal static partial class TestWithMoreThan6Params
    {
        [LoggerMessage(EventId = 8, Level = LogLevel.Error, Message = ""M9 {p1} {p2} {p3} {p4} {p5} {p6} {p7}"")]
        public static partial void Method9(ILogger logger, int p1, int p2, int p3, int p4, int p5, int p6, System.Collections.Generic.IEnumerable<int> p7);
    }
}";
            await VerifyAgainstBaselineUsingFile("TestWithMoreThan6Params.generated.txt", testSourceCode);
        }

        [Fact]
        public async Task TestBaseline_TestWithDynamicLogLevel_Success()
        {
            string testSourceCode = @"
namespace Microsoft.Extensions.Logging.Generators.Tests.TestClasses
{
    internal static partial class TestWithDynamicLogLevel
    {
        [LoggerMessage(EventId = 9, Message = ""M9"")]
        public static partial void M9(LogLevel level, ILogger logger);
    }
}";
            await VerifyAgainstBaselineUsingFile("TestWithDynamicLogLevel.generated.txt", testSourceCode);
        }

        [Fact]
        public async Task TestBaseline_TestWithNestedClass_Success()
        {
            string testSourceCode = @"
namespace Microsoft.Extensions.Logging.Generators.Tests.TestClasses
{
    namespace NestedNamespace
    {
        public static partial class MultiLevelNestedClass
        {
            public partial struct NestedStruct
            {
                internal partial record NestedRecord(string Name, string Address)
                { 
                    internal static partial class NestedClassTestsExtensions<T1> where T1 : Class1
                    {
                        internal static partial class NestedMiddleParentClass
                        {
                            internal static partial class Nested<T2> where T2 : Class2
                            {
                                [LoggerMessage(EventId = 9, Level = LogLevel.Debug, Message = ""M9"")]
                                public static partial void M9(ILogger logger);
                            }
                        }
                    }
                }
            }
        }
        internal class Class1 { }
        internal class Class2 { }
    }
}";
            await VerifyAgainstBaselineUsingFile("TestWithNestedClass.generated.txt", testSourceCode);
        }

        [Fact]
        public async Task TestBaseline_TestWithMultipleClassesStableOrder_Success()
        {
            string testSourceCode = @"
namespace Microsoft.Extensions.Logging.Generators.Tests.TestClasses
{
    internal static partial class ClassC
    {
        [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = ""Message from ClassC"")]
        static partial void LogC(ILogger logger);
    }
    internal static partial class ClassA
    {
        [LoggerMessage(EventId = 1, Level = LogLevel.Debug, Message = ""Message from ClassA"")]
        static partial void LogA(ILogger logger);
    }
    internal static partial class ClassB
    {
        [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = ""Message from ClassB"")]
        static partial void LogB(ILogger logger);
    }
}";
            await VerifyAgainstBaselineUsingFile("TestWithMultipleClassesStableOrder.generated.txt", testSourceCode);
        }

#if ROSLYN4_0_OR_GREATER
        [Fact]
        public async Task TestBaseline_TestWithFileScopedNamespace_Success()
        {
            string testSourceCode = @"
namespace Microsoft.Extensions.Logging.Generators.Tests.TestClasses;

internal static partial class TestWithDefaultValues
{
    [LoggerMessage]
    public static partial void M0(ILogger logger, LogLevel level);
}";
            await VerifyAgainstBaselineUsingFile("TestWithDefaultValues.generated.txt", testSourceCode);
        }
#endif

        [Fact]
        public async Task TestBaseline_TestWithNestedClassWithGenericTypesWithAttributes_Success()
        {
            string testSourceCode = @"
namespace Microsoft.Extensions.Logging.Generators.Tests.TestClasses
{
    public partial class GenericTypeWithAttribute<[Foo] A, [Bar] B, C>
    {
        public void M0<D>(A a, B b, C c, ILogger logger) => Log<D>.M0(logger, a, b, c);
        private static partial class Log<[Foo] D>
        {
            [LoggerMessage(EventId = 42, Level = LogLevel.Debug, Message = ""a = {a}; b = {b}; c = {c}"")]
            public static partial void M0(ILogger logger, A a, B b, C c);
        }
    }

    [AttributeUsage(AttributeTargets.GenericParameter)]
    public sealed class FooAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.GenericParameter)]
    public sealed class BarAttribute : Attribute { }
}";
            await VerifyAgainstBaselineUsingFile("TestWithNestedClassWithGenericTypesWithAttributes.generated.txt", testSourceCode);
        }

#if ROSLYN4_8_OR_GREATER
        [Fact]
        public async Task TestBaseline_TestWithLoggerFromPrimaryConstructor_Success()
        {
            string testSourceCode = @"
namespace Microsoft.Extensions.Logging.Generators.Tests.TestClasses
{
    internal partial class TestWithLoggerFromPrimaryConstructor(ILogger logger)
    {
        [LoggerMessage(EventId = 0, Level = LogLevel.Debug, Message = ""M0"")]
        public partial void M0();
    }
}";
            await VerifyAgainstBaselineUsingFile("TestWithLoggerFromPrimaryConstructor.generated.txt", testSourceCode);
        }

        [Fact]
        public async Task TestBaseline_TestWithLoggerFromPrimaryConstructorWithParameterUsedInMethod_Success()
        {
            string testSourceCode = @"
namespace Microsoft.Extensions.Logging.Generators.Tests.TestClasses
{
    internal partial class TestWithLoggerFromPrimaryConstructorWithParameterUsedInMethod(ILogger logger)
    {
        [LoggerMessage(EventId = 0, Level = LogLevel.Debug, Message = ""M0"")]
        public partial void M0();

        private void M1()
        {
            logger.LogInformation(""M1"");
        }
    }
}";
            await VerifyAgainstBaselineUsingFile("TestWithLoggerFromPrimaryConstructorWithParameterUsedInMethod.generated.txt", testSourceCode);
        }

        [Fact]
        public async Task TestBaseline_TestWithLoggerInFieldAndFromPrimaryConstructor_UsesField()
        {
            string testSourceCode = @"
namespace Microsoft.Extensions.Logging.Generators.Tests.TestClasses
{
    internal partial class TestWithLoggerFromPrimaryConstructor(ILogger logger)
    {
        private readonly ILogger _logger = logger;

        [LoggerMessage(EventId = 0, Level = LogLevel.Debug, Message = ""M0"")]
        public partial void M0();
    }
}";
            await VerifyAgainstBaselineUsingFile("TestWithLoggerInFieldAndFromPrimaryConstructor.generated.txt", testSourceCode);
        }

        [Fact]
        public async Task TestBaseline_TestWithRefReadOnlyParam_Success()
        {
            string testSourceCode = @"
namespace Microsoft.Extensions.Logging.Generators.Tests.TestClasses
{
    internal static partial class TestWithRefReadOnlyParam
    {
        [LoggerMessage(EventId = 0, Level = LogLevel.Debug, Message = ""Parameter {p1}"")]
        public static partial void M(ILogger logger, ref readonly int p1);
    }
}";
            await VerifyAgainstBaselineUsingFile("TestWithRefReadOnlyParam.generated.txt", testSourceCode);
        }
#endif

        [Fact]
        public void GenericTypeParameterAttributesAreRetained()
        {
            var type = typeof(TestClasses.NestedClassWithGenericTypesWithAttributesTestsExtensions<,,>).GetTypeInfo();

            Assert.Equal(3, type.GenericTypeParameters.Length);
            Assert.NotNull(type.GenericTypeParameters[0].GetCustomAttribute<TestClasses.FooAttribute>());
            Assert.NotNull(type.GenericTypeParameters[1].GetCustomAttribute<TestClasses.BarAttribute>());
        }

        [Theory]
        [InlineData(@"Foo \\ bar: {foo}", null)]
        [InlineData(@"Foo \\\\ bar: {foo}", null)]
        [InlineData(@"Foo \"" bar: {foo}", null)]
        [InlineData(@"Foo \x22 bar: {foo}", @"Foo \"" bar: {foo}")]
        [InlineData(@"Foo \u0022 bar: {foo}", @"Foo \"" bar: {foo}")]
        [InlineData(@"Foo \r bar: {foo}", null)]
        [InlineData(@"Foo \x0d bar: {foo}", @"Foo \r bar: {foo}")]
        [InlineData(@"Foo \u000d bar: {foo}", @"Foo \r bar: {foo}")]
        [InlineData(@"Foo \n bar: {foo}", null)]
        [InlineData(@"Foo \x0a bar: {foo}", @"Foo \n bar: {foo}")]
        [InlineData(@"Foo \u000a bar: {foo}", @"Foo \n bar: {foo}")]
        [InlineData(@"Foo \0 bar: {foo}", null)]
        [InlineData(@"Foo \x00 bar: {foo}", @"Foo \0 bar: {foo}")]
        [InlineData(@"Foo \u0000 bar: {foo}", @"Foo \0 bar: {foo}")]
        [InlineData(@"Foo \x1f bar: {foo}", @"Foo \u001f bar: {foo}")]
        [InlineData(@"Foo \u001f bar: {foo}", null)]
        public async Task EmittedMessageIsWellFormed(string message, string? expectedMessage)
        {
            var code =
                $$"""
                namespace Test
                {
                    using Microsoft.Extensions.Logging;

                    partial class C
                    {
                        [LoggerMessage(EventId = 5230, Level = LogLevel.Information, Message = "{{message}}")]
                        static partial void Test(ILogger logger, string foo);
                    }
                }
                """;

            var (diagnostics, generatedSources) = await RoslynTestUtils
                .RunGenerator(
                    new LoggerMessageGenerator(),
                    new[] { typeof(ILogger).Assembly, typeof(LoggerMessageAttribute).Assembly },
                    new[] { code },
                    includeBaseReferences: true)
                .ConfigureAwait(false);

            Assert.Empty(diagnostics);
            Assert.Single(generatedSources);

            var generatedSource = generatedSources[0];
            var src = generatedSource.SourceText.ToString();
            Assert.Contains($"\"{expectedMessage ?? message}\"", src);

            var generatedSourceDiagnostics = generatedSource.SyntaxTree.GetDiagnostics();
            Assert.Empty(generatedSourceDiagnostics);
        }

        [Fact]
        public async Task TestBaseline_TestWithGenericMethods_Success()
        {
            string testSourceCode = @"
namespace Microsoft.Extensions.Logging.Generators.Tests.TestClasses
{
    internal static partial class TestWithGenericMethods
    {
        [LoggerMessage(EventId = 0, Level = LogLevel.Trace, Message = ""M0 {code}"")]
        public static partial void M0<TCode>(ILogger logger, TCode code) where TCode : struct, System.Enum;

        [LoggerMessage(EventId = 1, Level = LogLevel.Debug, Message = ""M1 {value} {extra}"")]
        public static partial void M1<T1, T2>(ILogger logger, T1 value, T2 extra) where T1 : class where T2 : new();

        [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = ""M2 {value}"")]
        public static partial void M2<T>(ILogger logger, T value);
    }
}";
            await VerifyAgainstBaselineUsingFile("TestWithGenericMethods.generated.txt", testSourceCode);
        }

        private async Task VerifyAgainstBaselineUsingFile(string filename, string testSourceCode)
        {
            string baseline = LineEndingsHelper.Normalize(File.ReadAllText(Path.Combine("Baselines", filename)));
            string[] expectedLines = baseline.Replace("%VERSION%", typeof(LoggerMessageGenerator).Assembly.GetName().Version?.ToString())
                                             .Split([Environment.NewLine], StringSplitOptions.None);

            var (d, r) = await RoslynTestUtils.RunGenerator(
                new LoggerMessageGenerator(),
                new[] { typeof(ILogger).Assembly, typeof(LoggerMessageAttribute).Assembly },
                new[] { testSourceCode }).ConfigureAwait(false);

            Assert.Empty(d);
            Assert.Single(r);

            if (PlatformDetection.IsNetFramework)
            {
                expectedLines = expectedLines.Select(line => line.Replace(
                    "string.Create(global::System.Globalization.CultureInfo.InvariantCulture, ",
                    "global::System.FormattableString.Invariant(")).ToArray();
            }

            Assert.True(RoslynTestUtils.CompareLines(expectedLines, r[0].SourceText,
                out string errorMessage), errorMessage);
        }
    }
}
