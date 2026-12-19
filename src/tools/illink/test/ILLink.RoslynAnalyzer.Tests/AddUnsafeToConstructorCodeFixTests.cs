// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if UNSAFE_MIGRATION
using System.Threading.Tasks;
using ILLink.CodeFix;
using Xunit;

namespace ILLink.RoslynAnalyzer.Tests
{
    /// <summary>
    /// Verifies that a constructor whose initializer calls a requires-unsafe constructor is marked <c>unsafe</c>.
    /// </summary>
    public class AddUnsafeToConstructorCodeFixTests
    {
        [Fact]
        public async Task ThisInitializer_MarksConstructorUnsafe()
        {
            // The unsafe constructor's initializer is an unsafe context, so the argument needs no context of its own.
            var source = """
                class Program
                {
                    static unsafe void* Get() => null;

                    public Program()
                        {|CS9362:: this({|CS9362:Get()|})|}
                    {
                    }

                    public unsafe Program(void* x)
                    {
                    }
                }
                """;
            var fixedSource = """
                class Program
                {
                    static unsafe void* Get() => null;

                    public unsafe Program()
                        : this(Get())
                    {
                    }

                    public unsafe Program(void* x)
                    {
                    }
                }
                """;

            await UnsafeMigrationTestHelpers
                .CreateCodeFixTest<DynamicallyAccessedMembersAnalyzer, AddUnsafeToConstructorCodeFixProvider>(source, fixedSource)
                .RunAsync();
        }

        [Fact]
        public async Task BaseInitializer_MarksConstructorUnsafe()
        {
            var source = """
                class Base
                {
                    public unsafe Base(int value) { }
                }

                class Derived : Base
                {
                    public Derived()
                        {|CS9362:: base(0)|}
                    {
                    }
                }
                """;
            var fixedSource = """
                class Base
                {
                    public unsafe Base(int value) { }
                }

                class Derived : Base
                {
                    public unsafe Derived()
                        : base(0)
                    {
                    }
                }
                """;

            await UnsafeMigrationTestHelpers
                .CreateCodeFixTest<DynamicallyAccessedMembersAnalyzer, AddUnsafeToConstructorCodeFixProvider>(source, fixedSource)
                .RunAsync();
        }

        [Fact]
        public async Task UnsafeArgumentOfSafeConstructorCall_NoFix()
        {
            // Only the argument needs a context: unsafe(...) covers it without changing the constructor's contract.
            var source = """
                class Program
                {
                    static unsafe int Get() => 0;

                    public Program()
                        : this({|CS9362:Get()|})
                    {
                    }

                    public Program(int x)
                    {
                    }
                }
                """;

            await UnsafeMigrationTestHelpers
                .CreateCodeFixTest<DynamicallyAccessedMembersAnalyzer, AddUnsafeToConstructorCodeFixProvider>(source)
                .RunAsync();
        }
    }
}
#endif
