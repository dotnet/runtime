// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if UNSAFE_MIGRATION
using System.Threading.Tasks;
using ILLink.CodeFix;
using Xunit;

namespace ILLink.RoslynAnalyzer.Tests
{
    /// <summary>
    /// Verifies that <c>IL5009</c> requires a <c>// SAFETY:</c> comment on <c>unsafe</c> blocks and expressions.
    /// </summary>
    public class UnsafeBlockMissingSafetyCommentAnalyzerTests
    {
        [Fact]
        public async Task CommentEndingPreviousLine_DoesNotDocumentBlock()
        {
            var source = """
                class C
                {
                    void M(int* p)
                    {
                        M(p); // SAFETY: Documents the call.
                        {|IL5009:unsafe|}
                        {
                            *p = 0;
                        }

                        // SAFETY: Audited.
                        unsafe
                        {
                            *p = 1;
                        }

                        int x = /* SAFETY: Audited. */ unsafe(*p);
                    }
                }
                """;

            var test = UnsafeMigrationTestHelpers.CreateAnalyzerTest<UnsafeBlockMissingSafetyCommentAnalyzer>(source);
            await test.RunAsync();
        }

        [Fact]
        public async Task FixerKeepsLineEndings()
        {
            var source = """
                class C
                {
                    void M(int* p)
                    {
                        {|IL5009:unsafe|}
                        {
                            *p = 0;
                        }
                    }
                }
                """.ReplaceLineEndings("\n");
            var fixedSource = """
                class C
                {
                    void M(int* p)
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            *p = 0;
                        }
                    }
                }
                """.ReplaceLineEndings("\n");

            var test = UnsafeMigrationTestHelpers
                .CreateCodeFixTest<UnsafeBlockMissingSafetyCommentAnalyzer, AddSafetyCommentCodeFixProvider>(source, fixedSource);
            await test.RunAsync();
        }
    }
}
#endif
