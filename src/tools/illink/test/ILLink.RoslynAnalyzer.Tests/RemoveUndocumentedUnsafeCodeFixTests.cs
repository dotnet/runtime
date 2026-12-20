// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if UNSAFE_MIGRATION
using System.Threading.Tasks;
using ILLink.CodeFix;
using Xunit;

namespace ILLink.RoslynAnalyzer.Tests
{
    /// <summary>
    /// Verifies the <c>IL5005</c> fixer removes legacy unsafe scopes without weakening pointer compatibility.
    /// Explicit and extended-layout cases confirm that required <c>CS9392</c> markers remain <c>unsafe</c>.
    /// </summary>
    public class RemoveUndocumentedUnsafeCodeFixTests
    {
        [Fact]
        public async Task RemovesUnsafeFromOrdinaryMember()
        {
            var source = """
                class C
                {
                    public {|IL5005:unsafe|} void M() { }
                }
                """;
            var fixedSource = """
                class C
                {
                    public void M() { }
                }
                """;

            var test = UnsafeMigrationTestHelpers
                .CreateCodeFixTest<UnsafeMemberMissingSafetyDocumentationAnalyzer, RemoveUndocumentedUnsafeCodeFixProvider>(
                    source,
                    fixedSource);
            await test.RunAsync();
        }

        [Fact]
        public async Task RemovesUnsafeFromAccessor()
        {
            var source = """
                class C
                {
                    public int P
                    {
                        {|IL5005:unsafe|} get => 0;
                        set { }
                    }
                }
                """;
            var fixedSource = """
                class C
                {
                    public int P
                    {
                        get => 0;
                        set { }
                    }
                }
                """;

            var test = UnsafeMigrationTestHelpers
                .CreateCodeFixTest<UnsafeMemberMissingSafetyDocumentationAnalyzer, RemoveUndocumentedUnsafeCodeFixProvider>(
                    source,
                    fixedSource);
            await test.RunAsync();
        }

        [Fact]
        public async Task KeepsUnsafeForConstructorCallingRequiresUnsafeConstructor()
        {
            // Only an unsafe constructor's initializer may call a requires-unsafe constructor.
            var source = """
                class C
                {
                    public {|IL5005:unsafe|} C()
                        : this(null)
                    {
                    }

                    public {|IL5005:unsafe|} C(int* x)
                    {
                    }
                }
                """;

            var test = UnsafeMigrationTestHelpers
                .CreateCodeFixTest<UnsafeMemberMissingSafetyDocumentationAnalyzer, RemoveUndocumentedUnsafeCodeFixProvider>(source, source);
            await test.RunAsync();
        }

        [Fact]
        public async Task KeepsUnsafeForInactivePointerDereference()
        {
            // The other configuration relies on the modifier's lexical unsafe context.
            var source = """
                class C
                {
                    public {|IL5005:unsafe|} void M(int x)
                    {
                #if NEVER_DEFINED
                        int* p = &x;
                        *p = 0;
                #endif
                    }
                }
                """;

            var test = UnsafeMigrationTestHelpers
                .CreateCodeFixTest<UnsafeMemberMissingSafetyDocumentationAnalyzer, RemoveUndocumentedUnsafeCodeFixProvider>(source, source);
            await test.RunAsync();
        }

        [Fact]
        public async Task RemovesUnsafeForInactiveStackalloc()
        {
            // A stackalloc needs no unsafe context since dotnet/roslyn#86294.
            var source = """
                using System;

                class C
                {
                    public {|IL5005:unsafe|} void M()
                    {
                #if NEVER_DEFINED
                        Span<byte> buffer = stackalloc byte[16];
                #endif
                    }
                }
                """;
            var fixedSource = """
                using System;

                class C
                {
                    public void M()
                    {
                #if NEVER_DEFINED
                        Span<byte> buffer = stackalloc byte[16];
                #endif
                    }
                }
                """;

            var test = UnsafeMigrationTestHelpers
                .CreateCodeFixTest<UnsafeMemberMissingSafetyDocumentationAnalyzer, RemoveUndocumentedUnsafeCodeFixProvider>(source, fixedSource);
            await test.RunAsync();
        }

        [Fact]
        public async Task KeepsUnsafeForExplicitLayoutField()
        {
            var source = """
                using System.Runtime.InteropServices;

                [StructLayout(LayoutKind.Explicit)]
                class C
                {
                    [FieldOffset(0)]
                    public {|IL5005:unsafe|} int F;
                }
                """;

            var test = UnsafeMigrationTestHelpers
                .CreateCodeFixTest<UnsafeMemberMissingSafetyDocumentationAnalyzer, RemoveUndocumentedUnsafeCodeFixProvider>(source);
            await test.RunAsync();
        }

        [Fact]
        public async Task KeepsUnsafeForExplicitLayoutProperty()
        {
            var source = """
                using System.Runtime.InteropServices;

                [StructLayout(LayoutKind.Explicit)]
                class C
                {
                    [field: FieldOffset(0)]
                    public {|IL5005:unsafe|} int P { get; set; }
                }
                """;

            var test = UnsafeMigrationTestHelpers
                .CreateCodeFixTest<UnsafeMemberMissingSafetyDocumentationAnalyzer, RemoveUndocumentedUnsafeCodeFixProvider>(source);
            await test.RunAsync();
        }

        [Fact]
        public async Task KeepsUnsafeForExplicitLayoutEvent()
        {
            var source = """
                using System;
                using System.Runtime.InteropServices;

                [StructLayout(LayoutKind.Explicit)]
                class C
                {
                    [field: FieldOffset(0)]
                    public {|IL5005:unsafe|} event Action E;
                }
                """;

            var test = UnsafeMigrationTestHelpers
                .CreateCodeFixTest<UnsafeMemberMissingSafetyDocumentationAnalyzer, RemoveUndocumentedUnsafeCodeFixProvider>(source);
            await test.RunAsync();
        }

        [Fact]
        public async Task KeepsUnsafeForExtendedLayoutField()
        {
            var source = """
                using System.Runtime.InteropServices;

                [ExtendedLayout(ExtendedLayoutKind.CUnion)]
                struct S
                {
                    public {|IL5005:unsafe|} int F;
                }
                """;

            var test = UnsafeMigrationTestHelpers
                .CreateCodeFixTest<UnsafeMemberMissingSafetyDocumentationAnalyzer, RemoveUndocumentedUnsafeCodeFixProvider>(source);
            await test.RunAsync();
        }

        [Fact]
        public async Task FixAllKeepsUnsafeOnPointerSignatures()
        {
            var source = """
                class C
                {
                    public {|IL5005:unsafe|} void M() { }
                    public {|IL5005:unsafe|} int* Pointer(int* value) => value;
                }
                """;
            var fixedSource = """
                class C
                {
                    public void M() { }
                    public {|IL5005:unsafe|} int* Pointer(int* value) => value;
                }
                """;

            var test = UnsafeMigrationTestHelpers
                .CreateCodeFixTest<UnsafeMemberMissingSafetyDocumentationAnalyzer, RemoveUndocumentedUnsafeCodeFixProvider>(
                    source,
                    fixedSource);
            test.BatchFixedCode = fixedSource;
            test.FixedState.MarkupHandling = Microsoft.CodeAnalysis.Testing.MarkupMode.Allow;
            test.BatchFixedState.MarkupHandling = Microsoft.CodeAnalysis.Testing.MarkupMode.Allow;
            await test.RunAsync();
        }
    }
}
#endif
