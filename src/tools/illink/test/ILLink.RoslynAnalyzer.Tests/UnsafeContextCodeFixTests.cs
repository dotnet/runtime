// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if UNSAFE_MIGRATION
using System.Threading.Tasks;
using ILLink.CodeFix;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Testing;
using Xunit;

namespace ILLink.RoslynAnalyzer.Tests
{
    /// <summary>
    /// Verifies that <see cref="UnsafeContextCodeFixProvider"/> introduces audited inner unsafe contexts for the
    /// unsafe-v2 diagnostics (CS9360, CS9362, CS9363, CS9376 and CS9403).
    /// </summary>
    public partial class UnsafeContextCodeFixTests
    {
        private static Task VerifyAsync(
            string source,
            string fixedSource,
            string? equivalenceKey = null,
            bool updatedMemorySafetyRules = true,
            int? iterations = null,
            CodeFixTestBehaviors behaviors = CodeFixTestBehaviors.None,
            string? filePath = null)
        {
            var test = new CSharpCodeFixVerifier<DynamicallyAccessedMembersAnalyzer, UnsafeContextCodeFixProvider>.Test
            {
                CodeActionEquivalenceKey = equivalenceKey,
                CodeFixTestBehaviors = behaviors,
            };
            if (filePath is null)
            {
                test.TestCode = source;
                test.FixedCode = fixedSource;
            }
            else
            {
                test.TestState.Sources.Add((filePath, source));
                test.FixedState.Sources.Add((filePath, fixedSource));
            }

            if (iterations is not null)
            {
                test.NumberOfIncrementalIterations = iterations;
                test.NumberOfFixAllIterations = iterations;
            }

            test.SolutionTransforms.Add((solution, projectId) => SetOptions(solution, projectId, updatedMemorySafetyRules));
            return test.RunAsync();
        }

        private static Solution SetOptions(Solution solution, ProjectId projectId, bool updatedMemorySafetyRules)
        {
            var project = solution.GetProject(projectId)!;
            var parseOptions = ((CSharpParseOptions)project.ParseOptions!).WithLanguageVersion(LanguageVersion.Preview);
            var compilationOptions = ((CSharpCompilationOptions)project.CompilationOptions!).WithAllowUnsafe(true);
            if (updatedMemorySafetyRules)
            {
#pragma warning disable RSEXPERIMENTAL006
                compilationOptions = compilationOptions.WithMemorySafetyRulesVersion(MemorySafetyRulesVersion.Version2);
#pragma warning restore RSEXPERIMENTAL006
            }

            return solution
                .WithProjectParseOptions(projectId, parseOptions)
                .WithProjectCompilationOptions(projectId, compilationOptions);
        }

        [Fact]
        public Task ExpressionStatement()
        {
            return VerifyAsync("""
                class C
                {
                    static unsafe void M() { }

                    void Caller()
                    {
                        // Leading comment.
                        {|CS9362:M()|};
                    }
                }
                """, """
                class C
                {
                    static unsafe void M() { }

                    void Caller()
                    {
                        // Leading comment.
                        // SAFETY: To be audited
                        unsafe
                        {
                            M();
                        }
                    }
                }
                """);
        }

        [Fact]
        public Task SplitsDeclarationUsedAfterBlock()
        {
            return VerifyAsync("""
                class C
                {
                    static unsafe int M() => 0;

                    int Caller()
                    {
                        var value = {|CS9362:M()|};
                        return value + 1;
                    }
                }
                """, """
                class C
                {
                    static unsafe int M() => 0;

                    int Caller()
                    {
                        int value;
                        // SAFETY: To be audited
                        unsafe
                        {
                            value = M();
                        }
                        return value + 1;
                    }
                }
                """);
        }

        [Fact]
        public Task PointerDereferences_MergeAdjacentAndProportionateGap()
        {
            return VerifyAsync("""
                class C
                {
                    void M(int* p, int offset)
                    {
                        {|CS9360:*|}p = 1;
                        offset += 4;
                        p{|CS9360:[|}offset] = 2;
                    }
                }
                """, """
                class C
                {
                    void M(int* p, int offset)
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            *p = 1;
                            offset += 4;
                            p[offset] = 2;
                        }
                    }
                }
                """);
        }

        [Fact]
        public Task ExpressionBodiedMember_ConvertsToGetAccessor()
        {
            return VerifyAsync("""
                class C
                {
                    int* _p;

                    int Value => {|CS9360:*|}_p;
                }
                """, """
                class C
                {
                    int* _p;

                    int Value
                    {
                        get
                        {
                            // SAFETY: To be audited
                            unsafe
                            {
                                return *_p;
                            }
                        }
                    }
                }
                """);
        }

        [Fact]
        public Task VoidExpressionBody_ConvertsToBlockBody()
        {
            return VerifyAsync("""
                class C
                {
                    static unsafe void M() { }

                    void Caller() => {|CS9362:M()|};
                }
                """, """
                class C
                {
                    static unsafe void M() { }

                    void Caller()
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            M();
                        }
                    }
                }
                """);
        }

        [Theory]
        [InlineData("/* After expression. */")]
        [InlineData("// After expression.")]
        public Task VoidExpressionBody_KeepsComments(string trailingComment)
        {
            return VerifyAsync($$"""
                class C
                {
                    static unsafe void M() { }

                    void Caller() /* Before arrow. */ => /* After arrow. */ {|CS9362:M()|} {{trailingComment}}
                        /* Before semicolon. */; // After semicolon.
                }
                """, $$"""
                class C
                {
                    static unsafe void M() { }

                    void Caller()
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            /* Before arrow. */
                            /* After arrow. */
                            M() {{trailingComment}}
                            /* Before semicolon. */;
                        }
                    } // After semicolon.
                }
                """);
        }

        [Fact]
        public Task VoidLambdaBody_KeepsTrailingComment()
        {
            return VerifyAsync("""
                class C
                {
                    static unsafe void M() { }

                    void Caller()
                    {
                        System.Action action = () => {|CS9362:M()|} /* After expression. */;
                        action();
                    }
                }
                """, """
                class C
                {
                    static unsafe void M() { }

                    void Caller()
                    {
                        System.Action action = () =>
                        {
                            // SAFETY: To be audited
                            unsafe
                            {
                                M() /* After expression. */;
                            }
                        };
                        action();
                    }
                }
                """);
        }

        [Fact]
        public Task FieldInitializer()
        {
            return VerifyAsync("""
                class C
                {
                    static unsafe int M() => 0;

                    [System.Obsolete]
                    static int s_value = {|CS9362:M()|};
                }
                """, """
                class C
                {
                    static unsafe int M() => 0;

                    [System.Obsolete]
                    static int s_value = /* SAFETY: To be audited */ unsafe(M());
                }
                """);
        }
    }
}
#endif
