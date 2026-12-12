// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Interop.Analyzers;
using Xunit;
using static Microsoft.Interop.Analyzers.ConvertToSourceGeneratedInteropFixer;

using VerifyCS = Microsoft.Interop.UnitTests.Verifiers.CSharpCodeFixVerifier<
    Microsoft.Interop.Analyzers.ConvertToLibraryImportAnalyzer,
    Microsoft.Interop.Analyzers.ConvertToLibraryImportFixer>;

namespace LibraryImportGenerator.UnitTests
{
    public class ConvertToLibraryImportFixerTests
    {
        private const string ConvertToLibraryImportKey = "ConvertToLibraryImport";

        [Fact]
        public async Task Basic()
        {
            string source = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist")]
                    public static extern int [|Method|](out int ret);
                }
                """;
            // Fixed source will have CS8795 (Partial method must have an implementation) without generator run
            string fixedSource = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist")]
                    public static partial int {|CS8795:Method|}(out int ret);
                }
                """;
            await VerifyCodeFixAsync(
                source,
                fixedSource);
        }

        [Fact]
        public async Task ImplicitPrivateAccessibility()
        {
            string source = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist")]
                    static extern int [|Method|]();
                }
                """;
            string fixedSource = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist")]
                    private static partial int {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSource);
        }

        [Fact]
        public async Task Comments()
        {
            string source = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    // P/Invoke
                    [DllImport(/*name*/"DoesNotExist")] // comment
                    public static extern int [|Method1|](out int ret);

                    /** P/Invoke **/
                    [DllImport("DoesNotExist") /*name*/]
                    // < ... >
                    public static extern int [|Method2|](out int ret);
                }
                """;
            // Fixed source will have CS8795 (Partial method must have an implementation) without generator run
            string fixedSource = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    // P/Invoke
                    [LibraryImport(/*name*/"DoesNotExist")] // comment
                    public static partial int {|CS8795:Method1|}(out int ret);

                    /** P/Invoke **/
                    [LibraryImport("DoesNotExist") /*name*/]
                    // < ... >
                    public static partial int {|CS8795:Method2|}(out int ret);
                }
                """;
            await VerifyCodeFixAsync(
                source,
                fixedSource);
        }

        [Fact]
        public async Task MultipleAttributes()
        {
            string source = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [System.ComponentModel.Description("Test"), DllImport("DoesNotExist")]
                    public static extern int [|Method1|](out int ret);

                    [System.ComponentModel.Description("Test")]
                    [DllImport("DoesNotExist")]
                    [return: MarshalAs(UnmanagedType.I4)]
                    public static extern int [|Method2|](out int ret);
                }
                """;
            // Fixed source will have CS8795 (Partial method must have an implementation) without generator run
            string fixedSource = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [System.ComponentModel.Description("Test"), LibraryImport("DoesNotExist")]
                    public static partial int {|CS8795:Method1|}(out int ret);

                    [System.ComponentModel.Description("Test")]
                    [LibraryImport("DoesNotExist")]
                    [return: MarshalAs(UnmanagedType.I4)]
                    public static partial int {|CS8795:Method2|}(out int ret);
                }
                """;
            await VerifyCodeFixAsync(
                source,
                fixedSource);
        }

        [Fact]
        public async Task NamedArguments()
        {
            string source = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", EntryPoint = "Entry")]
                    public static extern int [|Method1|](out int ret);

                    [DllImport("DoesNotExist", EntryPoint = "Entry", CharSet = CharSet.Unicode)]
                    public static extern string [|Method2|](out int ret);
                }
                """;
            // Fixed source will have CS8795 (Partial method must have an implementation) without generator run
            string fixedSource = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "Entry")]
                    public static partial int {|CS8795:Method1|}(out int ret);

                    [LibraryImport("DoesNotExist", EntryPoint = "Entry", StringMarshalling = StringMarshalling.Utf16)]
                    public static partial string {|CS8795:Method2|}(out int ret);
                }
                """;
            await VerifyCodeFixAsync(
                source,
                fixedSource);
        }

        [Fact]
        public async Task RemoveableNamedArguments()
        {
            string source = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", EntryPoint = "Entry", ExactSpelling = true)]
                    public static extern int [|Method|](out int ret);

                    [DllImport("DoesNotExist", BestFitMapping = false, EntryPoint = "Entry")]
                    public static extern int [|Method1|](out int ret);

                    [DllImport("DoesNotExist", ThrowOnUnmappableChar = false)]
                    public static extern int [|Method2|](out int ret);

                    [DllImport("DoesNotExist", PreserveSig = true)]
                    public static extern int [|Method3|](out int ret);

                    [DllImport("DoesNotExist", CharSet = CharSet.Unicode)]
                    public static extern int [|Method4|](out int ret);
                }
                """;
            // Fixed source will have CS8795 (Partial method must have an implementation) without generator run
            string fixedSource = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "Entry")]
                    public static partial int {|CS8795:Method|}(out int ret);

                    [LibraryImport("DoesNotExist", EntryPoint = "Entry")]
                    public static partial int {|CS8795:Method1|}(out int ret);

                    [LibraryImport("DoesNotExist")]
                    public static partial int {|CS8795:Method2|}(out int ret);

                    [LibraryImport("DoesNotExist")]
                    public static partial int {|CS8795:Method3|}(out int ret);

                    [LibraryImport("DoesNotExist")]
                    public static partial int {|CS8795:Method4|}(out int ret);
                }
                """;
            await VerifyCodeFixAsync(
                source,
                fixedSource);
        }

        [Fact]
        public async Task ReplaceableExplicitPlatformDefaultCallingConvention()
        {
            string source = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", CallingConvention = CallingConvention.Winapi, EntryPoint = "Entry")]
                    public static extern int [|Method1|](out int ret);
                }
                """;
            // Fixed source will have CS8795 (Partial method must have an implementation) without generator run
            string fixedSource = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "Entry")]
                    public static partial int {|CS8795:Method1|}(out int ret);
                }
                """;
            await VerifyCodeFixAsync(
                source,
                fixedSource);
        }

        [Theory]
        [InlineData(CallingConvention.Cdecl, typeof(CallConvCdecl))]
        [InlineData(CallingConvention.StdCall, typeof(CallConvStdcall))]
        [InlineData(CallingConvention.ThisCall, typeof(CallConvThiscall))]
        [InlineData(CallingConvention.FastCall, typeof(CallConvFastcall))]
        public async Task ReplaceableCallingConvention_DifferentLanguageVersions(CallingConvention callConv, Type callConvType)
        {
            string source = $$"""
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", CallingConvention = CallingConvention.{{callConv}}, EntryPoint = "Entry")]
                    public static extern int [|Method1|](out int ret);
                }
                """;
            // Fixed source will have CS8795 (Partial method must have an implementation) without generator run
            string fixedSourceWithArrayCreationExpression = $$"""
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "Entry")]
                    [UnmanagedCallConv(CallConvs = new System.Type[] { typeof({{callConvType.FullName}}) })]
                    public static partial int {|CS8795:Method1|}(out int ret);
                }
                """;
            string fixedSourceWithCollectionExpression = $$"""
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "Entry")]
                    [UnmanagedCallConv(CallConvs = [typeof({{callConvType.FullName}})])]
                    public static partial int {|CS8795:Method1|}(out int ret);
                }
                """;

            await VerifyCodeFixAsync(
                source,
                fixedSourceWithArrayCreationExpression,
                LanguageVersion.CSharp11);
            await VerifyCodeFixAsync(
                source,
                fixedSourceWithCollectionExpression,
                LanguageVersion.CSharp12);
        }

        [Theory]
        [InlineData("true", true)]
        [InlineData("when_types_exactly_match", true)]
        [InlineData("when_types_loosely_match", true)]
        [InlineData("false", false)]
        [InlineData("never", false)]
        [InlineData("true:warning", true)]
        [InlineData("when_types_exactly_match:warning", true)]
        [InlineData("when_types_loosely_match:warning", true)]
        [InlineData("false:warning", false)]
        [InlineData("never:warning", false)]
        public async Task ReplaceableCallingConvention_UserPreferenceOfCollectionExpressions(string optionValue, bool useCollectionExpression)
        {
            string source = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", CallingConvention = CallingConvention.Cdecl, EntryPoint = "Entry")]
                    public static extern int [|Method1|](out int ret);
                }
                """;
            string editorconfig = $"""
                root = true

                [*]
                dotnet_style_prefer_collection_expression = {optionValue}
                """;
            // Fixed source will have CS8795 (Partial method must have an implementation) without generator run
            string fixedSourceWithArrayCreationExpression = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "Entry")]
                    [UnmanagedCallConv(CallConvs = new System.Type[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
                    public static partial int {|CS8795:Method1|}(out int ret);
                }
                """;
            string fixedSourceWithCollectionExpression = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "Entry")]
                    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
                    public static partial int {|CS8795:Method1|}(out int ret);
                }
                """;

            await VerifyCodeFixAsync(
                source,
                useCollectionExpression ? fixedSourceWithCollectionExpression : fixedSourceWithArrayCreationExpression,
                LanguageVersion.CSharp12,
                editorconfig);
        }

        [Fact]
        public async Task PreferredAttributeOrder()
        {
            string source = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", SetLastError = true, EntryPoint = "Entry", CharSet = CharSet.Unicode)]
                    public static extern string [|Method|](out int ret);
                }
                """;
            // Fixed source will have CS8795 (Partial method must have an implementation) without generator run
            string fixedSource = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "Entry", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
                    public static partial string {|CS8795:Method|}(out int ret);
                }
                """;
            await VerifyCodeFixAsync(
                source,
                fixedSource);
        }

        [InlineData(CharSet.Ansi, 'A')]
        [InlineData(CharSet.Unicode, 'W')]
        [Theory]
        public async Task ExactSpelling_False_NoAutoCharSet_Provides_No_Suffix_And_Suffix_Fix(CharSet charSet, char suffix)
        {
            string source = $$"""
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", EntryPoint = "Entry", ExactSpelling = false, CharSet = CharSet.{{charSet}})]
                    public static extern void [|Method|]();
                }
                """;
            string fixedSourceNoSuffix = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "Entry")]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceNoSuffix, ImmutableDictionary<string, Option>.Empty);
            string fixedSourceWithSuffix = $$"""
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "Entry{{suffix}}")]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceWithSuffix, new Dictionary<string, Option> { { ConvertToLibraryImportFixer.SelectedSuffixOption, new Option.String(suffix.ToString()) } });
        }

        [Fact]
        public async Task ExactSpelling_False_AutoCharSet_Provides_No_Suffix_And_Both_Suffix_Fixes()
        {
            string source = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", EntryPoint = "Entry", ExactSpelling = false, CharSet = CharSet.Auto)]
                    public static extern void [|Method|]();
                }
                """;
            string fixedSourceNoSuffix = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "Entry")]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceNoSuffix, ImmutableDictionary<string, Option>.Empty);
            string fixedSourceWithASuffix = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "EntryA")]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceWithASuffix, new Dictionary<string, Option> { { ConvertToLibraryImportFixer.SelectedSuffixOption, new Option.String("A") } });
            string fixedSourceWithWSuffix = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "EntryW")]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceWithWSuffix, new Dictionary<string, Option> { { ConvertToLibraryImportFixer.SelectedSuffixOption, new Option.String("W") } });
        }

        [Fact]
        public async Task ExactSpelling_False_ImplicitAnsiCharSet_Provides_No_Suffix_And_Suffix_Fix()
        {
            string source = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", EntryPoint = "Entry", ExactSpelling = false)]
                    public static extern void [|Method|]();
                }
                """;
            string fixedSourceNoSuffix = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "Entry")]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceNoSuffix, ImmutableDictionary<string, Option>.Empty);
            string fixedSourceWithASuffix = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "EntryA")]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceWithASuffix, new Dictionary<string, Option> { { ConvertToLibraryImportFixer.SelectedSuffixOption, new Option.String("A") } });
        }

        [Fact]
        public async Task ExactSpelling_False_ConstantNonLiteralEntryPoint()
        {
            string source = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    private const string EntryPoint = "Entry";
                    [DllImport("DoesNotExist", EntryPoint = EntryPoint, CharSet = CharSet.Ansi, ExactSpelling = false)]
                    public static extern void [|Method|]();
                }
                """;
            string fixedSourceWithASuffix = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    private const string EntryPoint = "Entry";
                    [LibraryImport("DoesNotExist", EntryPoint = EntryPoint + "A")]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceWithASuffix, new Dictionary<string, Option> { { ConvertToLibraryImportFixer.SelectedSuffixOption, new Option.String("A") } });
        }

        [Fact]
        public async Task Implicit_ExactSpelling_False_Offers_Suffix_Fix()
        {
            string source = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", CharSet = CharSet.Ansi)]
                    public static extern void [|Method|]();
                }
                """;
            string fixedSourceWithASuffix = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "MethodA")]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceWithASuffix, new Dictionary<string, Option> { { ConvertToLibraryImportFixer.SelectedSuffixOption, new Option.String("A") } });
        }

        [Fact]
        public async Task ExactSpelling_False_NameOfEntryPoint()
        {
            string source = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    private const string Foo = "Bar";
                    [DllImport("DoesNotExist", EntryPoint = nameof(Foo), CharSet = CharSet.Ansi, ExactSpelling = false)]
                    public static extern void [|Method|]();
                }
                """;
            string fixedSourceWithASuffix = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    private const string Foo = "Bar";
                    [LibraryImport("DoesNotExist", EntryPoint = nameof(Foo) + "A")]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceWithASuffix, new Dictionary<string, Option> { { ConvertToLibraryImportFixer.SelectedSuffixOption, new Option.String("A") } });
        }

        [Fact]
        public async Task ExactSpelling_False_ImplicitEntryPointName()
        {
            string source = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", CharSet = CharSet.Ansi, ExactSpelling = false)]
                    public static extern void [|Method|]();
                }
                """;
            string fixedSourceWithASuffix = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "MethodA")]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceWithASuffix, new Dictionary<string, Option> { { ConvertToLibraryImportFixer.SelectedSuffixOption, new Option.String("A") } });
        }

        [InlineData(CharSet.Ansi, 'A')]
        [InlineData(CharSet.Unicode, 'W')]
        [Theory]
        public async Task SuffixPresent_ExactSpelling_False_NoAutoCharSet_Provides_No_Suffix_And_Suffix_Fix(CharSet charSet, char suffix)
        {
            string source = $$"""
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", EntryPoint = "Entry{{suffix}}", ExactSpelling = false, CharSet = CharSet.{{charSet}})]
                    public static extern void [|Method|]();
                }
                """;
            string fixedSourceNoSuffix = $$"""
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "Entry{{suffix}}")]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceNoSuffix, ImmutableDictionary<string, Option>.Empty);
        }

        [Fact]
        public async Task SuffixWPresent_ExactSpelling_False_AutoCharSet_Provides_No_Suffix_And_Both_Suffix_Fixes()
        {
            string source = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", EntryPoint = "EntryW", ExactSpelling = false, CharSet = CharSet.Auto)]
                    public static extern void [|Method|]();
                }
                """;
            string fixedSourceNoSuffix = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "EntryW")]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceNoSuffix, ImmutableDictionary<string, Option>.Empty);
            string fixedSourceWithASuffix = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "EntryWA")]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceWithASuffix, new Dictionary<string, Option> { { ConvertToLibraryImportFixer.SelectedSuffixOption, new Option.String("A") } });
        }

        [Fact]
        public async Task SuffixAPresent_ExactSpelling_False_AutoCharSet_Provides_No_Suffix_And_Both_Suffix_Fixes()
        {
            string source = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", EntryPoint = "EntryA", ExactSpelling = false, CharSet = CharSet.Auto)]
                    public static extern void [|Method|]();
                }
                """;
            string fixedSourceNoSuffix = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "EntryA")]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceNoSuffix, ImmutableDictionary<string, Option>.Empty);
            string fixedSourceWithASuffix = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "EntryAW")]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceWithASuffix, new Dictionary<string, Option> { { ConvertToLibraryImportFixer.SelectedSuffixOption, new Option.String("W") } });
        }

        [Fact]
        public async Task SuffixPresent_ExactSpelling_False_ImplicitAnsiCharSet_Provides_No_Suffix_And_Suffix_Fix()
        {
            string source = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", EntryPoint = "EntryA", ExactSpelling = false)]
                    public static extern void [|Method|]();
                }
                """;
            string fixedSourceWithNoAdditionalSuffix = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist", EntryPoint = "EntryA")]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceWithNoAdditionalSuffix, new Dictionary<string, Option> { { ConvertToLibraryImportFixer.SelectedSuffixOption, new Option.String("A") } });
        }

        [Fact]
        public async Task SuffixPresent_ExactSpelling_False_ConstantNonLiteralEntryPoint()
        {
            string source = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    private const string EntryPoint = "EntryA";
                    [DllImport("DoesNotExist", EntryPoint = EntryPoint, CharSet = CharSet.Ansi, ExactSpelling = false)]
                    public static extern void [|Method|]();
                }
                """;
            string fixedSourceWithASuffix = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    private const string EntryPoint = "EntryA";
                    [LibraryImport("DoesNotExist", EntryPoint = EntryPoint)]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceWithASuffix, ImmutableDictionary<string, Option>.Empty);
        }

        [Fact]
        public async Task SuffixPresent_Implicit_ExactSpelling_False_Offers_Suffix_Fix()
        {
            string source = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", CharSet = CharSet.Ansi)]
                    public static extern void [|MethodA|]();
                }
                """;
            string fixedSourceWithASuffix = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist")]
                    public static partial void {|CS8795:MethodA|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceWithASuffix, ImmutableDictionary<string, Option>.Empty);
        }

        [Fact]
        public async Task SuffixPresent_ExactSpelling_False_NameOfEntryPoint()
        {
            string source = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    private const string FooA = "BarA";
                    [DllImport("DoesNotExist", EntryPoint = nameof(FooA), CharSet = CharSet.Ansi, ExactSpelling = false)]
                    public static extern void [|Method|]();
                }
                """;
            string fixedSourceWithASuffix = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    private const string FooA = "BarA";
                    [LibraryImport("DoesNotExist", EntryPoint = nameof(FooA))]
                    public static partial void {|CS8795:Method|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceWithASuffix, ImmutableDictionary<string, Option>.Empty);
        }

        [Fact]
        public async Task SuffixPresent_ExactSpelling_False_ImplicitEntryPointName()
        {
            string source = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", CharSet = CharSet.Ansi, ExactSpelling = false)]
                    public static extern void [|MethodA|]();
                }
                """;
            string fixedSourceWithASuffix = """

                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist")]
                    public static partial void {|CS8795:MethodA|}();
                }
                """;
            await VerifyCodeFixAsync(source, fixedSourceWithASuffix, ImmutableDictionary<string, Option>.Empty);
        }

        [Fact]
        public async Task PreserveSigFalseSignatureModified()
        {
            string source = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", PreserveSig = false)]
                    public static extern void [|VoidMethod|](int param);
                    [DllImport("DoesNotExist", PreserveSig = false)]
                    public static extern long [|Method|](int param);

                    public static void Code()
                    {
                        Test.VoidMethod(1);
                        Test.Method(1);
                        long value = Test.Method(1);
                        value = Test.Method(1);
                    }
                }
                """;
            // Fixed source will have CS8795 (Partial method must have an implementation) without generator run
            string fixedSource = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist")]
                    public static partial int {|CS8795:VoidMethod|}(int param);
                    [LibraryImport("DoesNotExist")]
                    public static partial int {|CS8795:Method|}(int param, out long @return);

                    public static void Code()
                    {
                        Marshal.ThrowExceptionForHR(Test.VoidMethod(1));
                        Marshal.ThrowExceptionForHR(Test.Method(1, out _));
                        Marshal.ThrowExceptionForHR(Test.Method(1, out long value));
                        Marshal.ThrowExceptionForHR(Test.Method(1, out value));
                    }
                }
                """;
            await VerifyCodeFixAsync(
                source,
                fixedSource);
        }

        [Fact]
        public async Task MakeEnclosingTypesPartial()
        {
            string source = """
                using System.Runtime.InteropServices;

                class Enclosing
                {
                    class Test
                    {
                        [DllImport("DoesNotExist")]
                        public static extern int [|Method|](out int ret);
                        [DllImport("DoesNotExist")]
                        public static extern int [|Method2|](out int ret);
                        [DllImport("DoesNotExist")]
                        public static extern int [|Method3|](out int ret);
                    }
                }
                partial class EnclosingPartial
                {
                    class Test
                    {
                        [DllImport("DoesNotExist")]
                        public static extern int [|Method|](out int ret);
                        [DllImport("DoesNotExist")]
                        public static extern int [|Method2|](out int ret);
                        [DllImport("DoesNotExist")]
                        public static extern int [|Method3|](out int ret);
                    }
                }
                """;
            // Fixed source will have CS8795 (Partial method must have an implementation) without generator run
            string fixedSource = """
                using System.Runtime.InteropServices;

                partial class Enclosing
                {
                    partial class Test
                    {
                        [LibraryImport("DoesNotExist")]
                        public static partial int {|CS8795:Method|}(out int ret);
                        [LibraryImport("DoesNotExist")]
                        public static partial int {|CS8795:Method2|}(out int ret);
                        [LibraryImport("DoesNotExist")]
                        public static partial int {|CS8795:Method3|}(out int ret);
                    }
                }
                partial class EnclosingPartial
                {
                    partial class Test
                    {
                        [LibraryImport("DoesNotExist")]
                        public static partial int {|CS8795:Method|}(out int ret);
                        [LibraryImport("DoesNotExist")]
                        public static partial int {|CS8795:Method2|}(out int ret);
                        [LibraryImport("DoesNotExist")]
                        public static partial int {|CS8795:Method3|}(out int ret);
                    }
                }
                """;
            await VerifyCodeFixAsync(
                source,
                fixedSource);
        }

        [Fact]
        public async Task BooleanMarshalAsAdded()
        {
            string source = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist")]
                    public static extern bool [|Method|](bool b);
                }
                """;
            // Fixed source will have CS8795 (Partial method must have an implementation) without generator run
            string fixedSource = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist")]
                    [return: MarshalAs(UnmanagedType.Bool)]
                    public static partial bool {|CS8795:Method|}([MarshalAs(UnmanagedType.Bool)] bool b);
                }
                """;
            await VerifyCodeFixAsync(
                source,
                fixedSource);
        }

        // There's not a good way today to add a unit test for any changes to project settings from a code fix.
        // Roslyn does special testing for their cases.
        [Fact]
        public async Task FixThatAddsUnsafeToProjectUpdatesLibraryImport()
        {
            string source = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist")]
                    public static extern int [|Method|](out int ret);
                }
                """;
            // Fixed source will have CS8795 (Partial method must have an implementation) without generator run
            string fixedSource = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [LibraryImport("DoesNotExist")]
                    public static partial int {|CS8795:Method|}(out int ret);
                }
                """;
            await VerifyCodeFixNoUnsafeAsync(
                source,
                fixedSource,
                new Dictionary<string, Option> { { Option.AllowUnsafe, new Option.Bool(true) } });
        }

        [Fact]
        public async Task UserBlittableStructConvertsWithNoWarningCodeAction()
        {
            string source = """
                using System.Runtime.InteropServices;

                struct Blittable
                {
                    private short s;
                    private short t;
                }

                partial class Test
                {
                    [DllImport("DoesNotExist")]
                    public static extern void [|Method|](Blittable b);
                }
                """;
            // Fixed source will have CS8795 (Partial method must have an implementation) without generator run
            string fixedSource = """
                using System.Runtime.InteropServices;

                struct Blittable
                {
                    private short s;
                    private short t;
                }

                partial class Test
                {
                    [LibraryImport("DoesNotExist")]
                    public static partial void {|CS8795:Method|}(Blittable b);
                }
                """;
            await VerifyCodeFixAsync(
                source,
                fixedSource,
                ImmutableDictionary<string, Option>.Empty);
        }

        [Fact]
        public async Task UserNonBlittableStructConvertsOnlyWithWarningCodeAction()
        {
            string source = """
                using System.Runtime.InteropServices;

                struct NonBlittable
                {
                    private string s;
                    private short t;
                }

                partial class Test
                {
                    [DllImport("DoesNotExist")]
                    public static extern void [|Method|](NonBlittable b);
                }
                """;
            // Fixed source will have CS8795 (Partial method must have an implementation) without generator run
            string fixedSource = """
                using System.Runtime.InteropServices;

                struct NonBlittable
                {
                    private string s;
                    private short t;
                }

                partial class Test
                {
                    [LibraryImport("DoesNotExist")]
                    public static partial void {|CS8795:Method|}(NonBlittable b);
                }
                """;
            // Verify that we don't update this signature with the "no additional work required" action.
            await VerifyCodeFixAsync(
                source,
                source,
                ImmutableDictionary<string, Option>.Empty);

            await VerifyCodeFixAsync(
                source,
                fixedSource,
                new Dictionary<string, Option> { { Option.MayRequireAdditionalWork, new Option.Bool(true) } });
        }

        [Fact]
        public async Task UserBlittableStructFixAllConvertsOnlyNoWarningLocations()
        {
            string source = """
                using System.Runtime.InteropServices;

                struct Blittable
                {
                    private short s;
                    private short t;
                }

                struct NonBlittable
                {
                    private string s;
                    private short t;
                }

                partial class Test
                {
                    [DllImport("DoesNotExist")]
                    public static extern void [|Method|](int i);
                    [DllImport("DoesNotExist")]
                    public static extern void [|Method|](Blittable b);
                    [DllImport("DoesNotExist")]
                    public static extern void [|Method|](NonBlittable b);
                }
                """;
            // Fixed sources will have CS8795 (Partial method must have an implementation) without generator run
            string blittableOnlyFixedSource = """
                using System.Runtime.InteropServices;

                struct Blittable
                {
                    private short s;
                    private short t;
                }

                struct NonBlittable
                {
                    private string s;
                    private short t;
                }

                partial class Test
                {
                    [LibraryImport("DoesNotExist")]
                    public static partial void {|CS8795:Method|}(int i);
                    [LibraryImport("DoesNotExist")]
                    public static partial void {|CS8795:Method|}(Blittable b);
                    [DllImport("DoesNotExist")]
                    public static extern void [|Method|](NonBlittable b);
                }
                """;
            // Verify that we only fix the blittable cases, not the non-blittable cases.
            await VerifyCodeFixAsync(
                source,
                blittableOnlyFixedSource,
                ImmutableDictionary<string, Option>.Empty);
        }

        [Fact]
        public async Task UserNonBlittableStructFixAllConvertsAllLocations()
        {
            string source = """
                using System.Runtime.InteropServices;

                struct Blittable
                {
                    private short s;
                    private short t;
                }

                struct NonBlittable
                {
                    private string s;
                    private short t;
                }

                partial class Test
                {
                    [DllImport("DoesNotExist")]
                    public static extern void [|Method|](int i);
                    [DllImport("DoesNotExist")]
                    public static extern void [|Method|](Blittable b);
                    [DllImport("DoesNotExist")]
                    public static extern void [|Method|](NonBlittable b);
                }
                """;
            // Fixed sources will have CS8795 (Partial method must have an implementation) without generator run
            string nonBlittableOnlyFixedSource = """
                using System.Runtime.InteropServices;

                struct Blittable
                {
                    private short s;
                    private short t;
                }

                struct NonBlittable
                {
                    private string s;
                    private short t;
                }

                partial class Test
                {
                    [DllImport("DoesNotExist")]
                    public static extern void [|Method|](int i);
                    [DllImport("DoesNotExist")]
                    public static extern void [|Method|](Blittable b);
                    [LibraryImport("DoesNotExist")]
                    public static partial void {|CS8795:Method|}(NonBlittable b);
                }
                """;
            // Fixed sources will have CS8795 (Partial method must have an implementation) without generator run
            string allFixedSource = """
                using System.Runtime.InteropServices;

                struct Blittable
                {
                    private short s;
                    private short t;
                }

                struct NonBlittable
                {
                    private string s;
                    private short t;
                }

                partial class Test
                {
                    [LibraryImport("DoesNotExist")]
                    public static partial void {|CS8795:Method|}(int i);
                    [LibraryImport("DoesNotExist")]
                    public static partial void {|CS8795:Method|}(Blittable b);
                    [LibraryImport("DoesNotExist")]
                    public static partial void {|CS8795:Method|}(NonBlittable b);
                }
                """;

            // Verify that we fix all cases when we do fix-all on a P/Invoke with a non-blittable user type which
            // will require the user to write additional code.
            await VerifyCodeFixAsync(
                source,
                nonBlittableOnlyFixedSource,
                allFixedSource,
                new Dictionary<string, Option> { { Option.MayRequireAdditionalWork, new Option.Bool(true) } });
        }

        [Fact]
        public async Task BestFitMappingExplicitFalse()
        {
            string source = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", BestFitMapping = false)]
                    public static extern void [|Method|]();
                }

               """;

            string fixedSource = """
                 using System.Runtime.InteropServices;
                 partial class Test
                 {
                     [LibraryImport("DoesNotExist")]
                     public static partial void {|CS8795:Method|}();
                 }

                """;

            await VerifyCodeFixAsync(source, fixedSource);
        }

        [Fact]
        public async Task ThrowOnUnmappableCharExplicitFalse()
        {
            string source = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist", ThrowOnUnmappableChar = false)]
                    public static extern void [|Method|]();
                }

               """;

            string fixedSource = """
                 using System.Runtime.InteropServices;
                 partial class Test
                 {
                     [LibraryImport("DoesNotExist")]
                     public static partial void {|CS8795:Method|}();
                 }

                """;

            await VerifyCodeFixAsync(source, fixedSource);
        }

        [Fact]
        public async Task UnsafeModifierIsPreserved()
        {
            string source = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist")]
                    public static unsafe extern void [|Method|](int* i);
                }

               """;

            string fixedSource = """
                 using System.Runtime.InteropServices;
                 partial class Test
                 {
                     [LibraryImport("DoesNotExist")]
                     public static unsafe partial void {|CS8795:Method|}(int* i);
                 }

                """;

            await VerifyCodeFixAsync(source, fixedSource);
        }

        [Fact]
        public async Task SafeModifierIsPreserved()
        {
            string source = """
                using System.Runtime.InteropServices;
                partial class Test
                {
                    [DllImport("DoesNotExist")]
                    public static safe extern void [|Method|]();
                }

               """;

            string fixedSource = """
                 using System.Runtime.InteropServices;
                 partial class Test
                 {
                     [LibraryImport("DoesNotExist")]
                     public static safe partial void {|CS8795:Method|}();
                 }

                """;

            await VerifyCodeFixAsync(source, fixedSource, updatedMemorySafetyRules: true);
        }

        private static async Task VerifyCodeFixAsync(string source, string fixedSource, LanguageVersion languageVersion = LanguageVersion.Default, string? editorconfig = null, bool updatedMemorySafetyRules = false)
        {
            var test = new TestWithLanguageVersion
            {
                TestCode = source,
                FixedCode = fixedSource,
                LanguageVersion = updatedMemorySafetyRules ? LanguageVersion.Preview : languageVersion,
                UpdatedMemorySafetyRules = updatedMemorySafetyRules,
            };

            if (editorconfig is not null)
            {
                test.TestState.AnalyzerConfigFiles.Add(("/.editorconfig", editorconfig));
            }

            await test.RunAsync();
        }

        private static async Task VerifyCodeFixAsync(string source, string fixedSource, IDictionary<string, Option> options)
        {
            var test = new VerifyCS.Test
            {
                TestCode = source,
                FixedCode = fixedSource,
                CodeActionEquivalenceKey = Option.CreateEquivalenceKeyFromOptions(ConvertToLibraryImportKey, options.ToImmutableDictionary()),
            };

            test.FixedState.MarkupHandling = Microsoft.CodeAnalysis.Testing.MarkupMode.Allow;

            await test.RunAsync();
        }

        private static async Task VerifyCodeFixAsync(string source, string fixedSource, string batchFixedSource, IDictionary<string, Option> options)
        {
            var test = new VerifyCS.Test
            {
                TestCode = source,
                FixedCode = fixedSource,
                BatchFixedCode = batchFixedSource,
                CodeActionEquivalenceKey = Option.CreateEquivalenceKeyFromOptions(ConvertToLibraryImportKey, options.ToImmutableDictionary()),
            };

            test.FixedState.MarkupHandling = Microsoft.CodeAnalysis.Testing.MarkupMode.Allow;

            await test.RunAsync();
        }

        private static async Task VerifyCodeFixNoUnsafeAsync(string source, string fixedSource, IDictionary<string, Option> options)
        {
            var test = new TestNoUnsafe
            {
                TestCode = source,
                FixedCode = fixedSource,
                CodeActionEquivalenceKey = Option.CreateEquivalenceKeyFromOptions(ConvertToLibraryImportKey, options.ToImmutableDictionary()),
            };

            await test.RunAsync();
        }

        class TestNoUnsafe : VerifyCS.Test
        {
            protected override CompilationOptions CreateCompilationOptions() => ((CSharpCompilationOptions)base.CreateCompilationOptions()).WithAllowUnsafe(false);
        }

        class TestWithLanguageVersion : VerifyCS.Test
        {
            public LanguageVersion LanguageVersion { get; set; }

            public bool UpdatedMemorySafetyRules { get; set; }

            protected override ParseOptions CreateParseOptions() =>
                ((CSharpParseOptions)base.CreateParseOptions()).WithLanguageVersion(LanguageVersion);

            protected override CompilationOptions CreateCompilationOptions()
            {
                var options = (CSharpCompilationOptions)base.CreateCompilationOptions();
#pragma warning disable RSEXPERIMENTAL006
                return UpdatedMemorySafetyRules
                    ? options.WithMemorySafetyRulesVersion(MemorySafetyRulesVersion.Version2)
                    : options;
#pragma warning restore RSEXPERIMENTAL006
            }
        }
    }
}
