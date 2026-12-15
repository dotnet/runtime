// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Generates the bitonic sorters that vxsort uses for small arrays (bitonic_sort.*.generated.{h,cpp}).
//
// The files that are currently checked in can be regenerated in place from the repo root with:
//   ./dotnet.sh src/coreclr/gc/vxsort/smallsort/BitonicSortGenerator.cs --output-dir src/coreclr/gc/vxsort/smallsort --vector-isa AVX2 AVX512 --type int32_t int64_t --break-inline 4
//   ./dotnet.sh src/coreclr/gc/vxsort/smallsort/BitonicSortGenerator.cs --output-dir src/coreclr/gc/vxsort/smallsort --vector-isa NEON --type uint32_t
//   ./dotnet.sh src/coreclr/gc/vxsort/smallsort/BitonicSortGenerator.cs --output-dir src/coreclr/gc/vxsort/smallsort --vector-isa scalar --type uint64_t

#:package System.CommandLine@$(SystemCommandLineVersion)
#:property Configuration=Release
#:property TargetFramework=$(BundledNETCoreAppTargetFramework)
#:property PublishAot=false

using System.CommandLine;
using System.Text;

string[] vectorIsas = ["AVX2", "AVX512", "NEON", "scalar"];

var vectorIsaOption = new Option<string[]>("--vector-isa")
{
    Description = "Vector ISAs to generate.",
    AllowMultipleArgumentsPerToken = true,
    DefaultValueFactory = _ => ["all"],
};
vectorIsaOption.AcceptOnlyFromAmong([.. vectorIsas, "all"]);
var typeOption = new Option<string[]>("--type")
{
    Description = "Element types to generate (default: all types supported by the ISA).",
    AllowMultipleArgumentsPerToken = true,
};
typeOption.AcceptOnlyFromAmong("int32_t", "uint32_t", "float", "int64_t", "uint64_t", "double");
var breakInlineOption = new Option<int>("--break-inline") { Description = "Break inlining every N levels (0 never breaks it)." };
var outputOption = new Option<DirectoryInfo>("--output-dir") { Description = "Directory to generate into.", Required = true };

var rootCommand = new RootCommand("Generates the bitonic sorters that vxsort uses for small arrays.")
{
    vectorIsaOption,
    typeOption,
    breakInlineOption,
    outputOption,
};

rootCommand.SetAction(result =>
{
    string[] isas = result.GetValue(vectorIsaOption)!;
    if (isas.Contains("all"))
    {
        isas = vectorIsas;
    }

    string[]? types = result.GetValue(typeOption);
    int breakInline = result.GetValue(breakInlineOption);
    string outputDir = result.GetValue(outputOption)!.FullName;

    foreach (string isa in isas)
    {
        foreach (string type in BitonicIsa.SupportedTypes(isa).Where(t => types is not { Length: > 0 } || types.Contains(t)))
        {
            string fileName = $"bitonic_sort.{isa}.{type}.generated";
            Console.WriteLine($"Generating {fileName}.{{h,.cpp}}");

            var header = new CodeWriter();
            var source = new CodeWriter();
            BitonicIsa.Create(isa, type).Generate(header, source, fileName + ".h", breakInline);

            File.WriteAllText(Path.Combine(outputDir, fileName + ".h"), header.ToString());
            File.WriteAllText(Path.Combine(outputDir, fileName + ".cpp"), source.ToString());
        }
    }
});

return rootCommand.Parse(args).Invoke();

sealed class CodeWriter
{
    private readonly StringBuilder _builder = new();

    public void Print(string text = "") => _builder.Append(text).Append('\n');

    public override string ToString() => _builder.ToString().ReplaceLineEndings();
}

abstract class BitonicIsa(string type)
{
    private static readonly string[] s_allTypes = ["int32_t", "uint32_t", "float", "int64_t", "uint64_t", "double"];

    protected string T { get; } = type;

    public abstract string Name { get; }
    public abstract int VectorSize { get; }
    public abstract string VectorType { get; }

    public static int MaxBitonicSortVectors => 16;
    public static int LargestMergeVariantNeeded => NextPowerOf2(MaxBitonicSortVectors) / 2;

    public static IEnumerable<string> SupportedTypes(string isa) => isa switch
    {
        "AVX2" or "AVX512" => s_allTypes,
        "NEON" => ["int32_t", "uint32_t"],
        "scalar" => ["int64_t", "uint64_t", "double", "int32_t", "uint32_t", "float"],
        _ => throw new ArgumentException($"Non-supported vector machine-type: {isa}"),
    };

    public static BitonicIsa Create(string isa, string type) => isa switch
    {
        "AVX2" => new Avx2BitonicIsa(type),
        "AVX512" => new Avx512BitonicIsa(type),
        "NEON" => new NeonBitonicIsa(type),
        "scalar" => new ScalarBitonicIsa(type),
        _ => throw new ArgumentException($"Non-supported vector machine-type: {isa}"),
    };

    public void Generate(CodeWriter header, CodeWriter source, string headerName, int breakInline)
    {
        GeneratePrologue(header);
        Generate1vBasicSorters(header, ascending: true);
        Generate1vMergeSorters(header, ascending: true);
        Generate1vBasicSorters(header, ascending: false);
        Generate1vMergeSorters(header, ascending: false);
        for (int width = 2; width <= MaxBitonicSortVectors; width++)
        {
            // Allow breaking the inline chain once in a while (configurable)
            bool inline = breakInline == 0 || width % breakInline != 0;
            GenerateCompoundedSorter(header, width, ascending: true, inline);
            GenerateCompoundedSorter(header, width, ascending: false, inline);
            if (width <= LargestMergeVariantNeeded)
            {
                GenerateCompoundedMerger(header, width, ascending: true, inline);
                GenerateCompoundedMerger(header, width, ascending: false, inline);
            }
        }

        GenerateEntryPoints(header);
        GenerateMasterEntryPoint(header, source, headerName);
        GenerateEpilogue(header);
    }

    protected abstract void GeneratePrologue(CodeWriter f);
    protected abstract void GenerateEpilogue(CodeWriter f);
    protected abstract void Generate1vBasicSorters(CodeWriter f, bool ascending);
    protected abstract void Generate1vMergeSorters(CodeWriter f, bool ascending);
    protected abstract void GenerateCompoundedSorter(CodeWriter f, int width, bool ascending, bool inline);
    protected abstract void GenerateCompoundedMerger(CodeWriter f, int width, bool ascending, bool inline);
    protected abstract void GenerateEntryPoints(CodeWriter f);

    protected virtual void GenerateMasterEntryPoint(CodeWriter header, CodeWriter source, string headerName)
    {
        source.Print($$"""
            // Licensed to the .NET Foundation under one or more agreements.
            // The .NET Foundation licenses this file to you under the MIT license.

            #include "common.h"
            #include "{{headerName}}"

            using namespace vxsort;

            """);

        header.Print($"    static void sort({T} *ptr, size_t length);");

        source.Print($$"""
            void vxsort::smallsort::bitonic<{{T}}, vector_machine::{{Name}} >::sort({{T}} *ptr, size_t length) {
                const auto fullvlength = length / N;
                const int remainder = (int) (length - fullvlength * N);
                const auto v = fullvlength + ((remainder > 0) ? 1 : 0);
                switch(v) {
            """);
        for (int m = 1; m <= MaxBitonicSortVectors; m++)
        {
            source.Print($"        case {m}: sort_{m:D2}v_alt(ptr, remainder); break;");
        }

        source.Print("""
                }
            }
            """);
    }

    protected static int NativeSize(string type) => type is "int32_t" or "uint32_t" or "float" ? 4 : 8;

    protected static int NextPowerOf2(int v)
    {
        v--;
        v |= v >> 1;
        v |= v >> 2;
        v |= v >> 4;
        v |= v >> 8;
        v |= v >> 16;
        return v + 1;
    }

    protected static (int W1, int W2) Split(int width)
    {
        int w1 = NextPowerOf2(width) / 2;
        return (w1, width - w1);
    }

    protected static string D(int index) => $"d{index:D2}";
    protected static string Suffix(bool ascending) => ascending ? "ascending" : "descending";
    protected static string Inl(bool inline) => inline ? "INLINE" : "NOINLINE";

    protected static string ParamList(int start, int count) => string.Join(", ", Enumerable.Range(start, count).Select(D));
    protected string ParamDefList(int count) => string.Join(", ", Enumerable.Range(1, count).Select(p => $"{VectorType}& {D(p)}"));

    protected static string AutogeneratedBlabber => $"""
        // Licensed to the .NET Foundation under one or more agreements.
        // The .NET Foundation licenses this file to you under the MIT license.

        /////////////////////////////////////////////////////////////////////////////
        ////
        // This file was auto-generated by a tool at {DateTime.Now:yyyy-MM-dd HH:mm:ss}
        //
        // It is recommended you DO NOT directly edit this file but instead edit
        // the code-generator that generated this source file instead.
        /////////////////////////////////////////////////////////////////////////////
        """;
}

sealed class Avx2BitonicIsa(string type) : BitonicIsa(type)
{
    public override string Name => "AVX2";
    public override int VectorSize => 32 / NativeSize(T);
    public override string VectorType => T switch { "float" => "__m256", "double" => "__m256d", _ => "__m256i" };

    private string I2D(string v) => T switch { "double" => v, "float" => $"s2d({v})", _ => $"i2d({v})" };
    private string I2S(string v) => T switch { "double" => throw new InvalidOperationException("Incorrect Type"), "float" => $"i2s({v})", _ => v };
    private string D2I(string v) => T switch { "double" => v, "float" => $"d2s({v})", _ => $"d2i({v})" };
    private string S2I(string v) => T switch { "double" => throw new InvalidOperationException("Incorrect Type"), "float" => $"s2i({v})", _ => v };

    private string ShuffleX1(string v) => VectorSize == 8
        ? I2S($"_mm256_shuffle_epi32({S2I(v)}, 0xB1)")
        : D2I($"_mm256_shuffle_pd({I2D(v)}, {I2D(v)}, 0x5)");

    private string ShuffleX2(string v) => VectorSize == 8
        ? I2S($"_mm256_shuffle_epi32({S2I(v)}, 0x4E)")
        : D2I($"_mm256_permute4x64_pd({I2D(v)}, 0x4E)");

    private string ShuffleXR(string v) => VectorSize == 8
        ? I2S($"_mm256_shuffle_epi32({S2I(v)}, 0x1B)")
        : D2I($"_mm256_permute4x64_pd({I2D(v)}, 0x1B)");

    private string Blend(string v1, string v2, bool ascending, string mask32, string mask64)
    {
        (string a, string b) = ascending ? (v1, v2) : (v2, v1);
        return VectorSize == 8
            ? I2S($"_mm256_blend_epi32({S2I(a)}, {S2I(b)}, {mask32})")
            : D2I($"_mm256_blend_pd({I2D(a)}, {I2D(b)}, {mask64})");
    }

    private string BlendB1(string v1, string v2, bool ascending) => Blend(v1, v2, ascending, "0xAA", "0xA");
    private string BlendB2(string v1, string v2, bool ascending) => Blend(v1, v2, ascending, "0xCC", "0xC");
    private string BlendB4(string v1, string v2, bool ascending) => VectorSize == 8
        ? Blend(v1, v2, ascending, "0xF0", "")
        : throw new InvalidOperationException("Incorrect Size");

    private string Cross(string v) => VectorSize == 8
        ? D2I($"_mm256_permute4x64_pd({I2D(v)}, 0x4E)")
        : throw new InvalidOperationException("Incorrect Size");

    private string Reverse(string v) => VectorSize == 8
        ? D2I($"_mm256_permute4x64_pd(i2d(_mm256_shuffle_epi32({S2I(v)}, 0x1B)), 0x4E)")
        : D2I($"_mm256_permute4x64_pd({I2D(v)}, 0x1B)");

    // AVX2 has no 64-bit min/max, so those are done with a compare and a blend.
    private string Compare64(string v1, string v2) => T switch
    {
        "int64_t" => $"cmp = _mm256_cmpgt_epi64({v1}, {v2});",
        "uint64_t" => $"cmp = _mm256_cmpgt_epi64(_mm256_xor_si256(topBit, {v1}), _mm256_xor_si256(topBit, {v2}));",
        _ => "",
    };

    private string Min(string v1, string v2) => T switch
    {
        "int32_t" => $"_mm256_min_epi32({v1}, {v2})",
        "uint32_t" => $"_mm256_min_epu32({v1}, {v2})",
        "float" => $"_mm256_min_ps({v1}, {v2})",
        "double" => $"_mm256_min_pd({v1}, {v2})",
        _ => D2I($"_mm256_blendv_pd({I2D(v1)}, {I2D(v2)}, i2d(cmp))"),
    };

    private string Max(string v1, string v2) => T switch
    {
        "int32_t" => $"_mm256_max_epi32({v1}, {v2})",
        "uint32_t" => $"_mm256_max_epu32({v1}, {v2})",
        "float" => $"_mm256_max_ps({v1}, {v2})",
        "double" => $"_mm256_max_pd({v1}, {v2})",
        _ => D2I($"_mm256_blendv_pd({I2D(v2)}, {I2D(v1)}, i2d(cmp))"),
    };

    private string IntSuffix => VectorSize == 4 ? "epi64" : "epi32";
    private string IntType => T is "int64_t" or "uint64_t" ? "long long" : T.TrimStart('u');

    private string Load(string v, int offset) => T switch
    {
        "double" => $"_mm256_loadu_pd(({T} const *) ((__m256d const *) {v} + {offset}))",
        "float" => $"_mm256_loadu_ps(({T} const *) ((__m256 const *) {v} + {offset}))",
        _ => $"_mm256_lddqu_si256((__m256i const *) {v} + {offset});",
    };

    private string MaskLoad(string v, int offset, string mask) => T switch
    {
        "double" => $"_mm256_or_pd(_mm256_maskload_pd(({T} const *) ((__m256d const *) {v} + {offset}), {mask}), _mm256_andnot_pd(i2d(mask), _mm256_set1_pd(MAX)))",
        "float" => $"_mm256_or_ps(_mm256_maskload_ps(({T} const *) ((__m256 const *) {v} + {offset}), {mask}), _mm256_andnot_ps(i2s(mask), _mm256_set1_ps(MAX)))",
        _ => $"_mm256_or_si256(_mm256_maskload_{IntSuffix}(({IntType} const *) ((__m256i const *) {v} + {offset}), {mask}), _mm256_andnot_si256({mask}, _mm256_set1_{(VectorSize == 4 ? "epi64x" : "epi32")}(MAX)))",
    };

    private string Store(string ptr, int offset, string value) => T switch
    {
        "double" => $"_mm256_storeu_pd(({T} *) ((__m256d *)  {ptr} + {offset}), {value})",
        "float" => $"_mm256_storeu_ps(({T} *) ((__m256 *)  {ptr} + {offset}), {value})",
        _ => $"_mm256_storeu_si256((__m256i *) {ptr} + {offset}, {value})",
    };

    private string MaskStore(string ptr, int offset, string value, string mask) => T switch
    {
        "double" => $"_mm256_maskstore_pd(({T} *) ((__m256d *)  {ptr} + {offset}), {mask}, {value})",
        "float" => $"_mm256_maskstore_ps(({T} *) ((__m256 *)  {ptr} + {offset}), {mask}, {value})",
        _ => $"_mm256_maskstore_{IntSuffix}(({IntType} *) ((__m256i *) {ptr} + {offset}), {mask}, {value})",
    };

    private string MaybeCmp => T is "int64_t" or "uint64_t" ? ", cmp" : "";
    private string MaybeTopBit => T == "uint64_t" ? $"\n        {VectorType} topBit = _mm256_set1_epi64x(1LLU << 63);" : "";

    protected override void GeneratePrologue(CodeWriter f)
    {
        f.Print($$"""
            {{AutogeneratedBlabber}}

            #ifndef BITONIC_SORT_AVX2_{{T.ToUpperInvariant()}}_H
            #define BITONIC_SORT_AVX2_{{T.ToUpperInvariant()}}_H

            #if defined(__clang__)
            #pragma clang attribute push (__attribute__((target("avx2"))), apply_to = any(function))
            #elif defined(__GNUC__)
            #pragma GCC push_options
            #pragma GCC target("avx2")
            #endif

            #include <immintrin.h>
            #include "bitonic_sort.h"

            #define i2d _mm256_castsi256_pd
            #define d2i _mm256_castpd_si256
            #define i2s _mm256_castsi256_ps
            #define s2i _mm256_castps_si256
            #define s2d _mm256_castps_pd
            #define d2s _mm256_castpd_ps

            namespace vxsort {
            namespace smallsort {

            extern "C" const uint8_t mask_table_4[M4_SIZE];
            extern "C" const uint8_t mask_table_8[M8_SIZE];

            template<> struct bitonic<{{T}}, AVX2> {
                static const int N = {{VectorSize}};
                static constexpr {{T}} MAX = std::numeric_limits<{{T}}>::max();
            public:

            """);
    }

    protected override void GenerateEpilogue(CodeWriter f)
    {
        f.Print("""

            };
            }
            }

            #undef i2d
            #undef d2i
            #undef i2s
            #undef s2i
            #undef s2d
            #undef d2s

            #if defined(__clang__)
            #pragma clang attribute pop
            #elif defined(__GNUC__)
            #pragma GCC pop_options
            #endif
            #endif
            """ + "\n    ");
    }

    protected override void Generate1vBasicSorters(CodeWriter f, bool ascending)
    {
        f.Print($$"""
                static INLINE void sort_01v_{{Suffix(ascending)}}({{ParamDefList(1)}}) {
                        {{VectorType}}  min, max, s{{MaybeCmp}};{{MaybeTopBit}}

                        s = {{ShuffleX1("d01")}};
                        {{Compare64("s", "d01")}}
                        min = {{Min("s", "d01")}};
                        max = {{Max("s", "d01")}};
                        d01 = {{BlendB1("min", "max", ascending)}};

                        s = {{ShuffleXR("d01")}};
                        {{Compare64("s", "d01")}}
                        min = {{Min("s", "d01")}};
                        max = {{Max("s", "d01")}};
                        d01 = {{BlendB2("min", "max", ascending)}};

                        s = {{ShuffleX1("d01")}};
                        {{Compare64("s", "d01")}}
                        min = {{Min("s", "d01")}};
                        max = {{Max("s", "d01")}};
                        d01 = {{BlendB1("min", "max", ascending)}};
            """);

        if (VectorSize == 8)
        {
            f.Print($$"""

                            s = {{Reverse("d01")}};
                            min = {{Min("s", "d01")}};
                            max = {{Max("s", "d01")}};
                            d01 = {{BlendB4("min", "max", ascending)}};

                            s = {{ShuffleX2("d01")}};
                            min = {{Min("s", "d01")}};
                            max = {{Max("s", "d01")}};
                            d01 = {{BlendB2("min", "max", ascending)}};

                            s = {{ShuffleX1("d01")}};
                            min = {{Min("s", "d01")}};
                            max = {{Max("s", "d01")}};
                            d01 = {{BlendB1("min", "max", ascending)}};
                """);
        }

        f.Print("}");
    }

    protected override void Generate1vMergeSorters(CodeWriter f, bool ascending)
    {
        f.Print($$"""
                static INLINE void sort_01v_merge_{{Suffix(ascending)}}({{ParamDefList(1)}}) {
                        {{VectorType}}  min, max, s{{MaybeCmp}};{{MaybeTopBit}}
            """);

        if (VectorSize == 8)
        {
            f.Print($$"""

                            s = {{Cross("d01")}};
                            min = {{Min("s", "d01")}};
                            max = {{Max("s", "d01")}};
                            d01 = {{BlendB4("min", "max", ascending)}};
                """);
        }

        f.Print($$"""

                        s = {{ShuffleX2("d01")}};
                        {{Compare64("s", "d01")}}
                        min = {{Min("s", "d01")}};
                        max = {{Max("s", "d01")}};
                        d01 = {{BlendB2("min", "max", ascending)}};

                        s = {{ShuffleX1("d01")}};
                        {{Compare64("s", "d01")}}
                        min = {{Min("s", "d01")}};
                        max = {{Max("s", "d01")}};
                        d01 = {{BlendB1("min", "max", ascending)}};
                }
            """);
    }

    protected override void GenerateCompoundedSorter(CodeWriter f, int width, bool ascending, bool inline)
    {
        (int w1, int w2) = Split(width);
        f.Print($$"""
                static {{Inl(inline)}} void sort_{{width:D2}}v_{{Suffix(ascending)}}({{ParamDefList(width)}}) {
                    {{VectorType}}  tmp{{MaybeCmp}};{{MaybeTopBit}}

                    sort_{{w1:D2}}v_{{Suffix(ascending)}}({{ParamList(1, w1)}});
                    sort_{{w2:D2}}v_{{Suffix(!ascending)}}({{ParamList(w1 + 1, w2)}});
            """);

        for (int r = w1 + 1; r <= width; r++)
        {
            int x = w1 + 1 - (r - w1);
            f.Print($$"""

                        tmp = {{D(r)}};
                        {{Compare64(D(x), D(r))}}
                        {{D(r)}} = {{Max(D(x), D(r))}};
                        {{D(x)}} = {{Min(D(x), "tmp")}};
                """);
        }

        f.Print($$"""

                    sort_{{w1:D2}}v_merge_{{Suffix(ascending)}}({{ParamList(1, w1)}});
                    sort_{{w2:D2}}v_merge_{{Suffix(ascending)}}({{ParamList(w1 + 1, w2)}});
                }
            """);
    }

    protected override void GenerateCompoundedMerger(CodeWriter f, int width, bool ascending, bool inline)
    {
        (int w1, int w2) = Split(width);
        f.Print($$"""
                static {{Inl(inline)}} void sort_{{width:D2}}v_merge_{{Suffix(ascending)}}({{ParamDefList(width)}}) {
                    {{VectorType}}  tmp{{MaybeCmp}};{{MaybeTopBit}}
            """);

        for (int r = w1 + 1; r <= width; r++)
        {
            int x = r - w1;
            f.Print($$"""

                        tmp = {{D(x)}};
                        {{Compare64(D(r), D(x))}}
                        {{D(x)}} = {{Min(D(r), D(x))}};
                        {{Compare64(D(r), "tmp")}}
                        {{D(r)}} = {{Max(D(r), "tmp")}};
                """);
        }

        f.Print($$"""

                    sort_{{w1:D2}}v_merge_{{Suffix(ascending)}}({{ParamList(1, w1)}});
                    sort_{{w2:D2}}v_merge_{{Suffix(ascending)}}({{ParamList(w1 + 1, w2)}});
                }
            """);
    }

    protected override void GenerateEntryPoints(CodeWriter f)
    {
        for (int m = 1; m <= MaxBitonicSortVectors; m++)
        {
            f.Print($$"""

                        static NOINLINE void sort_{{m:D2}}v_alt({{T}} *ptr, int remainder) {
                            const auto mask = _mm256_cvtepi8_epi{{256 / VectorSize}}(_mm_loadu_si128((__m128i*)(mask_table_{{VectorSize}} + remainder * N)));

                """);

            for (int l = 0; l < m - 1; l++)
            {
                f.Print($"        {VectorType} {D(l + 1)} = {Load("ptr", l)};");
            }

            f.Print($"""
                        {VectorType} {D(m)} = {MaskLoad("ptr", m - 1, "mask")};
                        sort_{m:D2}v_ascending({ParamList(1, m)});
                """);

            for (int l = 0; l < m - 1; l++)
            {
                f.Print($"        {Store("ptr", l, D(l + 1))};");
            }

            f.Print($$"""
                        {{MaskStore("ptr", m - 1, D(m), "mask")}};
                    }
                """);
        }
    }
}

sealed class Avx512BitonicIsa(string type) : BitonicIsa(type)
{
    public override string Name => "AVX512";
    public override int VectorSize => 64 / NativeSize(T);
    public override string VectorType => T switch { "float" => "__m512", "double" => "__m512d", _ => "__m512i" };

    private string I2D(string v) => T switch { "double" => v, "float" => throw new InvalidOperationException("Incorrect Type"), _ => $"i2d({v})" };
    private string I2S(string v) => T switch { "double" => throw new InvalidOperationException("Incorrect Type"), "float" => $"i2s({v})", _ => v };
    private string D2I(string v) => T switch { "double" => v, "float" => throw new InvalidOperationException("Incorrect Type"), _ => $"d2i({v})" };
    private string S2I(string v) => T switch { "double" => throw new InvalidOperationException("Incorrect Type"), "float" => $"s2i({v})", _ => v };

    private string ShuffleS1(string v) => VectorSize == 16
        ? I2S($"_mm512_shuffle_epi32({S2I(v)}, _MM_PERM_CDAB)")
        : D2I($"_mm512_permute_pd({I2D(v)}, _MM_PERM_BBBB)");

    private string ShuffleX4(string v) => VectorSize == 16
        ? I2S($"_mm512_shuffle_epi32({S2I(v)}, _MM_PERM_ABCD)")
        : D2I($"_mm512_permutex_pd({I2D(v)}, _MM_PERM_ABCD)");

    private string ShuffleX8(string v)
    {
        if (VectorSize == 16)
        {
            string s1 = $"_mm512_shuffle_epi32({S2I(v)}, _MM_PERM_ABCD)";
            return I2S($"_mm512_permutex_epi64({s1}, _MM_PERM_BADC)");
        }

        string s2 = $"_mm512_permutex_pd({I2D(v)}, _MM_PERM_ABCD)";
        return D2I($"_mm512_shuffle_f64x2({s2}, {s2}, _MM_PERM_BADC)");
    }

    private string ShuffleS2(string v) => VectorSize == 16
        ? I2S($"_mm512_shuffle_epi32({S2I(v)}, _MM_PERM_BADC)")
        : D2I($"_mm512_permutex_pd({I2D(v)}, _MM_PERM_BADC)");

    private string ShuffleX16(string v)
    {
        if (VectorSize == 16)
        {
            string s1 = $"_mm512_shuffle_epi32({S2I(v)}, _MM_PERM_ABCD)";
            return I2S($"_mm512_shuffle_i64x2({s1}, {s1}, _MM_PERM_ABCD)");
        }

        return D2I($"_mm512_shuffle_pd({I2D(v)}, {I2D(v)}, 0xB1)");
    }

    private string ShuffleS4(string v) => VectorSize == 16
        ? I2S($"_mm512_permutex_epi64({S2I(v)}, _MM_PERM_BADC)")
        : D2I($"_mm512_shuffle_f64x2({I2D(v)}, {I2D(v)}, _MM_PERM_BADC)");

    private string ShuffleS8(string v) => VectorSize == 16
        ? I2S($"_mm512_shuffle_i64x2({S2I(v)}, {S2I(v)}, _MM_PERM_BADC)")
        : D2I($"_mm512_shuffle_pd({I2D(v)}, {I2D(v)}, 0xB1)");

    private string TypeSuffix => T switch
    {
        "int32_t" => "epi32",
        "uint32_t" => "epu32",
        "float" => "ps",
        "int64_t" => "epi64",
        "uint64_t" => "epu64",
        _ => "pd",
    };

    private string Min(string v1, string v2) => $"_mm512_min_{TypeSuffix}({v1}, {v2})";
    private string Max(string v1, string v2) => $"_mm512_max_{TypeSuffix}({v1}, {v2})";

    private long Mask(int stride, bool ascending)
    {
        long b = (1L << stride) - 1;
        if (ascending)
        {
            b <<= stride;
        }

        long mask = 0;
        for (int size = VectorSize; size > 0; size -= stride * 2)
        {
            mask = (mask << (stride * 2)) | b;
        }

        return mask;
    }

    private string MaxWithBlend(string src, string v1, string v2, int stride, bool ascending) =>
        $"_mm512_mask_max_{TypeSuffix}({src}, 0x{Mask(stride, ascending):X4}, {v1}, {v2})";

    private string IntSuffix => VectorSize == 8 ? "epi64" : "epi32";

    private string Load(string v, int offset) => T switch
    {
        "double" => $"_mm512_loadu_pd(({T} const *) ((__m512d const *) {v} + {offset}))",
        "float" => $"_mm512_loadu_ps(({T} const *) ((__m512 const *) {v} + {offset}))",
        _ => $"_mm512_loadu_si512((__m512i const *) {v} + {offset});",
    };

    private string MaskLoad(string v, int offset, string mask) => T switch
    {
        "double" => $"""
            _mm512_mask_loadu_pd(_mm512_set1_pd(MAX),
                                                       {mask},
                                                       ({T} const *) ((__m512d const *) {v} + {offset}))
            """,
        "float" => $"""
            _mm512_mask_loadu_ps(_mm512_set1_ps(MAX),
                                                       {mask},
                                                       ({T} const *) ((__m512 const *) {v} + {offset}))
            """,
        _ => $"""
            _mm512_mask_loadu_{IntSuffix}(_mm512_set1_{IntSuffix}(MAX),
                                                          {mask},
                                                          ({T} const *) ((__m512i const *) {v} + {offset}))
            """,
    };

    private string Store(string ptr, int offset, string value) => T switch
    {
        "double" => $"_mm512_storeu_pd(({T} *) ((__m512d *)  {ptr} + {offset}), {value})",
        "float" => $"_mm512_storeu_ps(({T} *) ((__m512 *)  {ptr} + {offset}), {value})",
        _ => $"_mm512_storeu_si512((__m512i *) {ptr} + {offset}, {value})",
    };

    private string MaskStore(string ptr, int offset, string value, string mask) => T switch
    {
        "double" => $"_mm512_mask_storeu_pd(({T} *) ((__m512d *)  {ptr} + {offset}), {mask}, {value})",
        "float" => $"_mm512_mask_storeu_ps(({T} *) ((__m512 *)  {ptr} + {offset}), {mask}, {value})",
        _ => $"_mm512_mask_storeu_{IntSuffix}((__m512i *) {ptr} + {offset}, {mask}, {value})",
    };

    protected override void GeneratePrologue(CodeWriter f)
    {
        f.Print($$"""
            {{AutogeneratedBlabber}}

            #ifndef BITONIC_SORT_AVX512_{{T.ToUpperInvariant()}}_H
            #define BITONIC_SORT_AVX512_{{T.ToUpperInvariant()}}_H


            #if defined(__clang__)
            #pragma clang attribute push (__attribute__((target("avx512f"))), apply_to = any(function))
            #elif defined(__GNUC__)
            #pragma GCC push_options
            #pragma GCC target("avx512f")
            #endif

            #include <immintrin.h>
            #include "bitonic_sort.h"

            #define i2d _mm512_castsi512_pd
            #define d2i _mm512_castpd_si512
            #define i2s _mm512_castsi512_ps
            #define s2i _mm512_castps_si512
            #define s2d _mm512_castps_pd
            #define d2s _mm521_castpd_ps

            namespace vxsort {
            namespace smallsort {
            template<> struct bitonic<{{T}}, AVX512> {
                static const int N = {{VectorSize}};
                static constexpr {{T}} MAX = std::numeric_limits<{{T}}>::max();
            public:

            """);
    }

    protected override void GenerateEpilogue(CodeWriter f)
    {
        f.Print("""

            };
            }
            }

            #undef i2d
            #undef d2i
            #undef i2s
            #undef s2i
            #undef s2d
            #undef d2s

            #if defined(__clang__)
            #pragma clang attribute pop
            #elif defined(__GNUC__)
            #pragma GCC pop_options
            #endif
            #endif
            """);
    }

    protected override void Generate1vBasicSorters(CodeWriter f, bool ascending)
    {
        f.Print($$"""
                static INLINE void sort_01v_{{Suffix(ascending)}}({{ParamDefList(1)}}) {
                    {{VectorType}}  min, s;

                    s = {{ShuffleS1("d01")}};
                    min = {{Min("s", "d01")}};
                    d01 = {{MaxWithBlend("min", "s", "d01", 1, ascending)}};

                    s = {{ShuffleX4("d01")}};
                    min = {{Min("s", "d01")}};
                    d01 = {{MaxWithBlend("min", "s", "d01", 2, ascending)}};

                    s = {{ShuffleS1("d01")}};
                    min = {{Min("s", "d01")}};
                    d01 = {{MaxWithBlend("min", "s", "d01", 1, ascending)}};

                    s = {{ShuffleX8("d01")}};
                    min = {{Min("s", "d01")}};
                    d01 = {{MaxWithBlend("min", "s", "d01", 4, ascending)}};

                    s = {{ShuffleS2("d01")}};
                    min = {{Min("s", "d01")}};
                    d01 = {{MaxWithBlend("min", "s", "d01", 2, ascending)}};

                    s = {{ShuffleS1("d01")}};
                    min = {{Min("s", "d01")}};
                    d01 = {{MaxWithBlend("min", "s", "d01", 1, ascending)}};
            """);

        if (VectorSize == 16)
        {
            f.Print($$"""

                        s = {{ShuffleX16("d01")}};
                        min = {{Min("s", "d01")}};
                        d01 = {{MaxWithBlend("min", "s", "d01", 8, ascending)}};

                        s = {{ShuffleS4("d01")}};
                        min = {{Min("s", "d01")}};
                        d01 = {{MaxWithBlend("min", "s", "d01", 4, ascending)}};

                        s = {{ShuffleS2("d01")}};
                        min = {{Min("s", "d01")}};
                        d01 = {{MaxWithBlend("min", "s", "d01", 2, ascending)}};

                        s = {{ShuffleS1("d01")}};
                        min = {{Min("s", "d01")}};
                        d01 = {{MaxWithBlend("min", "s", "d01", 1, ascending)}};
                """);
        }

        f.Print("    }");
    }

    protected override void Generate1vMergeSorters(CodeWriter f, bool ascending)
    {
        f.Print($$"""
                static INLINE void sort_01v_merge_{{Suffix(ascending)}}({{ParamDefList(1)}}) {
                    {{VectorType}}  min, s;
            """);

        if (VectorSize == 16)
        {
            f.Print($$"""

                        s = {{ShuffleS8("d01")}};
                        min = {{Min("s", "d01")}};
                        d01 = {{MaxWithBlend("min", "s", "d01", 8, ascending)}};
                """);
        }

        f.Print($$"""

                    s = {{ShuffleS4("d01")}};
                    min = {{Min("s", "d01")}};
                    d01 = {{MaxWithBlend("min", "s", "d01", 4, ascending)}};

                    s = {{ShuffleS2("d01")}};
                    min = {{Min("s", "d01")}};
                    d01 = {{MaxWithBlend("min", "s", "d01", 2, ascending)}};

                    s = {{ShuffleS1("d01")}};
                    min = {{Min("s", "d01")}};
                    d01 = {{MaxWithBlend("min", "s", "d01", 1, ascending)}};
                }
            """);
    }

    protected override void GenerateCompoundedSorter(CodeWriter f, int width, bool ascending, bool inline)
    {
        (int w1, int w2) = Split(width);
        f.Print($$"""
                static {{Inl(inline)}} void sort_{{width:D2}}v_{{Suffix(ascending)}}({{ParamDefList(width)}}) {
                    {{VectorType}}  tmp;

                    sort_{{w1:D2}}v_{{Suffix(ascending)}}({{ParamList(1, w1)}});
                    sort_{{w2:D2}}v_{{Suffix(!ascending)}}({{ParamList(w1 + 1, w2)}});
            """);

        for (int r = w1 + 1; r <= width; r++)
        {
            int x = w1 + 1 - (r - w1);
            f.Print($$"""

                        tmp = {{D(r)}};
                        {{D(r)}} = {{Max(D(x), D(r))}};
                        {{D(x)}} = {{Min(D(x), "tmp")}};
                """);
        }

        f.Print($$"""

                    sort_{{w1:D2}}v_merge_{{Suffix(ascending)}}({{ParamList(1, w1)}});
                    sort_{{w2:D2}}v_merge_{{Suffix(ascending)}}({{ParamList(w1 + 1, w2)}});
                }
            """);
    }

    protected override void GenerateCompoundedMerger(CodeWriter f, int width, bool ascending, bool inline)
    {
        (int w1, int w2) = Split(width);
        f.Print($$"""
                static {{Inl(inline)}} void sort_{{width:D2}}v_merge_{{Suffix(ascending)}}({{ParamDefList(width)}}) {
                    {{VectorType}}  tmp;
            """);

        for (int r = w1 + 1; r <= width; r++)
        {
            int x = r - w1;
            f.Print($$"""

                        tmp = {{D(x)}};
                        {{D(x)}} = {{Min(D(r), D(x))}};
                        {{D(r)}} = {{Max(D(r), "tmp")}};
                """);
        }

        f.Print($$"""

                    sort_{{w1:D2}}v_merge_{{Suffix(ascending)}}({{ParamList(1, w1)}});
                    sort_{{w2:D2}}v_merge_{{Suffix(ascending)}}({{ParamList(w1 + 1, w2)}});
                }
            """);
    }

    protected override void GenerateEntryPoints(CodeWriter f)
    {
        string castTo = VectorSize == 8 ? "uint8_t" : "uint16_t";
        for (int m = 1; m <= MaxBitonicSortVectors; m++)
        {
            f.Print($$"""

                    static NOINLINE void sort_{{m:D2}}v_alt({{T}} *ptr, int remainder) {
                        const auto mask = ({{castTo}})(0x{{(1 << VectorSize) - 1:X}} >> ((N - remainder) & (N-1)));

                """);

            for (int l = 0; l < m - 1; l++)
            {
                f.Print($"        {VectorType} {D(l + 1)} = {Load("ptr", l)};");
            }

            f.Print($"""
                        {VectorType} {D(m)} = {MaskLoad("ptr", m - 1, "mask")};
                        sort_{m:D2}v_ascending({ParamList(1, m)});
                """);

            for (int l = 0; l < m - 1; l++)
            {
                f.Print($"        {Store("ptr", l, D(l + 1))};");
            }

            f.Print($$"""
                        {{MaskStore("ptr", m - 1, D(m), "mask")}};
                    }
                """);
        }
    }
}

sealed class NeonBitonicIsa(string type) : BitonicIsa(type)
{
    public override string Name => "NEON";
    public override int VectorSize => 16 / NativeSize(T);
    public override string VectorType => T == "int32_t" ? "int32x4_t" : "uint32x4_t";

    private string Sx => T == "int32_t" ? "s32" : "u32";

    private string SortVec(bool merger, string left, string right) => merger
        ? $"""

                  tmp = {left};
                  {left} = vminq_{Sx}({right}, {left});
                  {right} = vmaxq_{Sx}({right}, tmp);
          """
        : $"""

                  tmp = {right};
                  {right} = vmaxq_{Sx}({left}, {right});
                  {left} = vminq_{Sx}({left}, tmp);
          """;

    protected override void GeneratePrologue(CodeWriter f)
    {
        f.Print($$"""
            {{AutogeneratedBlabber}}

            #ifndef BITONIC_SORT_NEON_{{T.ToUpperInvariant()}}_H
            #define BITONIC_SORT_NEON_{{T.ToUpperInvariant()}}_H

            #include "bitonic_sort.h"
            #include <arm_neon.h>

            namespace vxsort {
            namespace smallsort {


            template<> struct bitonic<{{T}}, NEON> {
                static const int N = {{VectorSize}};
                static constexpr {{T}} MAX = std::numeric_limits<{{T}}>::max();

                static const {{T}} idxArray[];
                static const {{T}} maxvArray[];
                static const {{T}} mask1Array[];
                static const {{T}} mask2Array[];
                static const {{T}} mask13Array[];
                static const {{T}} mask23Array[];
            public:

            """);
    }

    protected override void GenerateEpilogue(CodeWriter f)
    {
        f.Print("""

            };
            }
            }

            #endif // BITONIC_SORT_NEON

            """ + "\n    ");
    }

    protected override void Generate1vBasicSorters(CodeWriter f, bool ascending)
    {
        string vt = VectorType;
        f.Print($$"""
                static INLINE void sort_01v_{{Suffix(ascending)}}({{ParamDefList(1)}}) {

                    // Sort (0,1) and (2,3)
                    {{vt}} b   = vrev64q_{{Sx}}(d01);
                    {{vt}} mn1 = vminq_{{Sx}}(d01, b);
                    {{vt}} mx1 = vmaxq_{{Sx}}(d01, b);
                    uint32x4x2_t t1 = vtrnq_{{Sx}}({{(ascending ? "mn1, mx1" : "mx1, mn1")}});
                    d01 = t1.val[0];

                    // Sort (0,2) and (1,3)
                    {{vt}} sh2  = vextq_{{Sx}}(d01, d01, 2);
                    {{vt}} mn2  = vminq_{{Sx}}(d01, sh2);
                    {{vt}} mx2  = vmaxq_{{Sx}}(d01, sh2);
                    d01 = vcombine_{{Sx}}(vget_low_{{Sx}}({{(ascending ? "mn2" : "mx2")}}), vget_high_{{Sx}}({{(ascending ? "mx2" : "mn2")}}));

                    // Sort (1,2)
                    {{vt}} sh1   = vextq_{{Sx}}(d01, d01, 1);
                    {{vt}} mn12  = vminq_{{Sx}}(d01, sh1);
                    {{vt}} mx12  = vmaxq_{{Sx}}(d01, sh1);
                    {{vt}} rot = vextq_{{Sx}}({{(ascending ? "mx12" : "mn12")}}, {{(ascending ? "mx12" : "mn12")}}, 3);
                    const {{vt}} mask1 = vld1q_{{Sx}}(mask1Array);
                    const {{vt}} mask2 = vld1q_{{Sx}}(mask2Array);
                    d01 = vbslq_{{Sx}}(mask1, {{(ascending ? "mn12" : "mx12")}}, d01);
                    d01 = vbslq_{{Sx}}(mask2, rot, d01);
                }

            """);
    }

    protected override void Generate1vMergeSorters(CodeWriter f, bool ascending)
    {
        string vt = VectorType;
        (string hiLo, string loHi) = ascending ? ("hi", "lo") : ("lo", "hi");
        (string mxMn, string mnMx) = ascending ? ("mx", "mn") : ("mn", "mx");
        f.Print($$"""
                static INLINE void sort_01v_merge_{{Suffix(ascending)}}({{ParamDefList(1)}}) {
                    const {{vt}} mask13 = vld1q_{{Sx}}(mask13Array);
                    const {{vt}} mask23 = vld1q_{{Sx}}(mask23Array);

                    // Cross half compare
                    {{vt}} t  = vrev64q_{{Sx}}(d01);
                    t  = vextq_{{Sx}}(t, t, 2);
                    {{vt}} lo = vminq_{{Sx}}(d01, t);
                    {{vt}} hi = vmaxq_{{Sx}}(d01, t);
                    d01 = vbslq_{{Sx}}(mask23, {{hiLo}}, {{loHi}});

                    // Sort (0,2) and (1,3)
                    {{vt}} sh = vextq_{{Sx}}(d01, d01, 2);
                    {{vt}} mn = vminq_{{Sx}}(d01, sh);
                    {{vt}} mx = vmaxq_{{Sx}}(d01, sh);
                    d01 = vbslq_{{Sx}}(mask23, {{mxMn}}, {{mnMx}});

                    // Sort (0,1) and (2,3)
                    sh = vrev64q_{{Sx}}(d01);
                    mn = vminq_{{Sx}}(d01, sh);
                    mx = vmaxq_{{Sx}}(d01, sh);
                    d01 = vbslq_{{Sx}}(mask13, {{mxMn}}, {{mnMx}});
                }

            """);
    }

    protected override void GenerateCompoundedSorter(CodeWriter f, int width, bool ascending, bool inline)
    {
        (int w1, int w2) = Split(width);
        f.Print($$"""
                static {{Inl(inline)}} void sort_{{width:D2}}v_{{Suffix(ascending)}}({{ParamDefList(width)}}) {
                    {{VectorType}} tmp;

                    sort_{{w1:D2}}v_{{Suffix(ascending)}}({{ParamList(1, w1)}});
                    sort_{{w2:D2}}v_{{Suffix(!ascending)}}({{ParamList(w1 + 1, w2)}});
            """);

        for (int r = w1 + 1; r <= width; r++)
        {
            int x = w1 + 1 - (r - w1);
            f.Print(SortVec(merger: false, D(x), D(r)));
        }

        f.Print($$"""

                    sort_{{w1:D2}}v_merge_{{Suffix(ascending)}}({{ParamList(1, w1)}});
                    sort_{{w2:D2}}v_merge_{{Suffix(ascending)}}({{ParamList(w1 + 1, w2)}});
                }

            """);
    }

    protected override void GenerateCompoundedMerger(CodeWriter f, int width, bool ascending, bool inline)
    {
        (int w1, int w2) = Split(width);
        f.Print($$"""
                static {{Inl(inline)}} void sort_{{width:D2}}v_merge_{{Suffix(ascending)}}({{ParamDefList(width)}}) {
                    {{VectorType}} tmp;
            """);

        for (int r = w1 + 1; r <= width; r++)
        {
            f.Print(SortVec(merger: true, D(r - w1), D(r)));
        }

        f.Print($$"""

                    sort_{{w1:D2}}v_merge_{{Suffix(ascending)}}({{ParamList(1, w1)}});
                    sort_{{w2:D2}}v_merge_{{Suffix(ascending)}}({{ParamList(w1 + 1, w2)}});
                }

            """);
    }

    protected override void GenerateEntryPoints(CodeWriter f)
    {
        string vt = VectorType;
        int vs = VectorSize;
        for (int m = 1; m <= MaxBitonicSortVectors; m++)
        {
            f.Print($$"""

                    static NOINLINE void sort_{{m:D2}}v_alt({{T}} *ptr, int remainder) {
                        const {{vt}} maxv = vld1q_{{Sx}}(maxvArray);
                        const {{vt}} idx = vld1q_{{Sx}}(idxArray);
                        const {{vt}} mask = vcltq_{{Sx}}(idx, vdupq_n_{{Sx}}(remainder ? remainder : 4));

                """);

            for (int l = 0; l < m - 1; l++)
            {
                f.Print($"        {vt} {D(l + 1)} = vld1q_{Sx}(reinterpret_cast<const uint32_t*>(ptr + {l * vs}));");
            }

            int last = m - 1;
            f.Print($"""
                        {vt} {D(last + 1)}_orig = vld1q_{Sx}(reinterpret_cast<const uint32_t*>(ptr + {last * vs}));
                        {vt} {D(last + 1)} = vbslq_{Sx}(mask, {D(last + 1)}_orig, maxv);

                        sort_{m:D2}v_ascending({ParamList(1, m)});

                """);

            for (int l = 0; l < m - 1; l++)
            {
                f.Print($"        vst1q_{Sx}(reinterpret_cast<uint32_t*>(ptr + {l * vs}), {D(l + 1)});");
            }

            f.Print($$"""
                        vst1q_{{Sx}}(reinterpret_cast<uint32_t*>(ptr + {{last * vs}}), vbslq_{{Sx}}(mask, {{D(last + 1)}}, {{D(last + 1)}}_orig));
                    }

                """);
        }
    }

    protected override void GenerateMasterEntryPoint(CodeWriter header, CodeWriter source, string headerName)
    {
        base.GenerateMasterEntryPoint(header, source, headerName);

        string prefix = $"const {T} vxsort::smallsort::bitonic<{T}, vector_machine::NEON >::";
        source.Print($$"""

                {{prefix}}idxArray[4]   = {0u, 1u, 2u, 3u};
                {{prefix}}maxvArray[4]  = {MAX, MAX, MAX, MAX};
                {{prefix}}mask1Array[4] = {0u, ~0u, 0u, 0u};
                {{prefix}}mask2Array[4] = {0u, 0u, ~0u, 0u};
                {{prefix}}mask13Array[4] = {0u, ~0u, 0u, ~0u};
                {{prefix}}mask23Array[4] = {0u, 0u, ~0u, ~0u};
            """ + "\n        ");
    }
}

sealed class ScalarBitonicIsa(string type) : BitonicIsa(type)
{
    public override string Name => "scalar";
    public override int VectorSize => 2;
    public override string VectorType => $"{T}_v";

    private static string SortVec(string cmp, string left, string right) => $"""

                if ({left}.a {cmp} {right}.a) std::swap({left}.a, {right}.a);
                if ({left}.b {cmp} {right}.b) std::swap({left}.b, {right}.b);
        """;

    protected override void GeneratePrologue(CodeWriter f)
    {
        f.Print($$"""
            {{AutogeneratedBlabber}}

            #ifndef BITONIC_SORT_SCALAR_{{T.ToUpperInvariant()}}_H
            #define BITONIC_SORT_SCALAR_{{T.ToUpperInvariant()}}_H

            #include "bitonic_sort.h"

            namespace vxsort {
            namespace smallsort {

            struct {{T}}_v
            {
             {{T}} a;
             {{T}} b;
            };

            template<> struct bitonic<{{T}}, scalar> {
                static const int N = {{VectorSize}};
                static constexpr {{T}} MAX = std::numeric_limits<{{T}}>::max();
            public:

            """);
    }

    protected override void GenerateEpilogue(CodeWriter f)
    {
        f.Print("""

            };
            }
            }

            #endif // BITONIC_SORT_SCALAR

            """ + "\n    ");
    }

    protected override void Generate1vBasicSorters(CodeWriter f, bool ascending)
    {
        f.Print($$"""
                static INLINE void sort_01v_{{Suffix(ascending)}}({{ParamDefList(1)}}) {
                    if (d01.a {{(ascending ? ">" : "<")}} d01.b) std::swap(d01.a, d01.b);
                }

            """);
    }

    protected override void Generate1vMergeSorters(CodeWriter f, bool ascending)
    {
        f.Print($$"""
                static INLINE void sort_01v_merge_{{Suffix(ascending)}}({{ParamDefList(1)}}) {
                    if (d01.a {{(ascending ? ">" : "<")}} d01.b) std::swap(d01.a, d01.b);
                }

            """);
    }

    protected override void GenerateCompoundedSorter(CodeWriter f, int width, bool ascending, bool inline)
    {
        (int w1, int w2) = Split(width);
        f.Print($$"""
                static {{Inl(inline)}} void sort_{{width:D2}}v_{{Suffix(ascending)}}({{ParamDefList(width)}}) {
                    sort_{{w1:D2}}v_{{Suffix(ascending)}}({{ParamList(1, w1)}});
                    sort_{{w2:D2}}v_{{Suffix(!ascending)}}({{ParamList(w1 + 1, w2)}});
            """);

        for (int r = w1 + 1; r <= width; r++)
        {
            f.Print(SortVec(">", D(w1 + 1 - (r - w1)), D(r)));
        }

        f.Print($$"""

                    sort_{{w1:D2}}v_merge_{{Suffix(ascending)}}({{ParamList(1, w1)}});
                    sort_{{w2:D2}}v_merge_{{Suffix(ascending)}}({{ParamList(w1 + 1, w2)}});
                }

            """);
    }

    protected override void GenerateCompoundedMerger(CodeWriter f, int width, bool ascending, bool inline)
    {
        (int w1, int w2) = Split(width);
        f.Print($"    static {Inl(inline)} void sort_{width:D2}v_merge_{Suffix(ascending)}({ParamDefList(width)}) {{");

        for (int r = w1 + 1; r <= width; r++)
        {
            f.Print(SortVec(">", D(r - w1), D(r)));
        }

        f.Print($$"""

                    sort_{{w1:D2}}v_merge_{{Suffix(ascending)}}({{ParamList(1, w1)}});
                    sort_{{w2:D2}}v_merge_{{Suffix(ascending)}}({{ParamList(w1 + 1, w2)}});
                }

            """);
    }

    protected override void GenerateEntryPoints(CodeWriter f)
    {
        for (int m = 1; m <= MaxBitonicSortVectors; m++)
        {
            f.Print($"\n    static NOINLINE void sort_{m:D2}v_alt({T} *ptr, int remainder) {{");
            for (int l = 0; l < m; l++)
            {
                f.Print($"        {VectorType} {D(l + 1)};");
            }

            f.Print();

            for (int l = 0; l < m - 1; l++)
            {
                f.Print($"""
                            {D(l + 1)}.a = *(ptr + {l * 2});
                            {D(l + 1)}.b = *(ptr + {l * 2 + 1});
                    """);
            }

            f.Print($"""
                        {D(m)}.a = *(ptr + {2 * (m - 1)});
                        {D(m)}.b = (remainder == 0) ? *(ptr + {2 * (m - 1) + 1}) : MAX;

                        sort_{m:D2}v_ascending({ParamList(1, m)});

                """);

            for (int l = 0; l < m - 1; l++)
            {
                f.Print($"""
                            *(ptr + {l * 2}) = {D(l + 1)}.a;
                            *(ptr + {l * 2 + 1}) = {D(l + 1)}.b;
                    """);
            }

            f.Print($$"""
                        *(ptr + {{2 * (m - 1)}}) = {{D(m)}}.a;
                        if (remainder == 0) *(ptr + {{2 * (m - 1) + 1}}) = {{D(m)}}.b;
                    }
                """);
        }
    }
}
