// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if UNSAFE_MIGRATION
using System.Threading.Tasks;
using ILLink.CodeFix;
using Xunit;

namespace ILLink.RoslynAnalyzer.Tests
{
    /// <summary>
    /// Verifies that <c>IL5010</c> requires a <c>// SAFETY:</c> comment on <c>safe</c> members and that the fixer
    /// inserts the placeholder below XML documentation.
    /// </summary>
    public class SafeModifierMissingJustificationAnalyzerTests
    {
        [Fact]
        public async Task ReportsUnjustifiedSafeMembers()
        {
            var source = """
                using System.Runtime.InteropServices;

                [StructLayout(LayoutKind.Explicit)]
                struct S
                {
                    [FieldOffset(0)]
                    public {|IL5010:safe|} int Field;
                }

                class C
                {
                    [DllImport("n")]
                    public static {|IL5010:safe|} extern int Extern();

                    /// <safety>XML documentation does not justify safe.</safety>
                    [DllImport("n")]
                    public static {|IL5010:safe|} extern int XmlOnly();
                }
                """;

            var test = UnsafeMigrationTestHelpers.CreateAnalyzerTest<SafeModifierMissingJustificationAnalyzer>(source);
            await test.RunAsync();
        }

        [Fact]
        public async Task AcceptsSafetyCommentLocations()
        {
            var source = """
                using System.Runtime.InteropServices;

                partial class C
                {
                    /// <summary>Documented.</summary>
                    // SAFETY: Audited.
                    [DllImport("n")]
                    public static safe extern int BelowDocumentation();

                    [DllImport("n")] // SAFETY: Audited.
                    public static safe extern int AfterAttribute();

                    [DllImport("n")]
                    // SAFETY: Audited.
                    [return: MarshalAs(UnmanagedType.I4)]
                    public static safe extern int BetweenAttributes();

                    [DllImport("n")]
                    // SAFETY: Audited.
                    public static safe extern int BeforeModifiers();

                    // SAFETY: Audited.
                    public static safe partial int Partial();
                }

                partial class C
                {
                    [DllImport("n")]
                    public static safe extern partial int Partial();
                }
                """;

            var test = UnsafeMigrationTestHelpers.CreateAnalyzerTest<SafeModifierMissingJustificationAnalyzer>(source);
            await test.RunAsync();
        }

        [Fact]
        public async Task FixerInsertsPlaceholderBelowDocumentation()
        {
            var source = """
                using System.Runtime.InteropServices;

                class C
                {
                    /// <summary>Documented.</summary>
                    [DllImport("n")]
                    public static {|IL5010:safe|} extern int M();
                }
                """;
            var fixedSource = """
                using System.Runtime.InteropServices;

                class C
                {
                    /// <summary>Documented.</summary>
                    // SAFETY: To be audited
                    [DllImport("n")]
                    public static safe extern int M();
                }
                """;

            var test = UnsafeMigrationTestHelpers
                .CreateCodeFixTest<SafeModifierMissingJustificationAnalyzer, AddSafetyCommentCodeFixProvider>(
                    source,
                    fixedSource);
            await test.RunAsync();
        }
    }
}
#endif
