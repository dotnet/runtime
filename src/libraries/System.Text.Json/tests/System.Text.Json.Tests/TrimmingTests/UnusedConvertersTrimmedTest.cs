// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json;

#nullable enable

internal static class Program
{
    [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026:RequiresUnreferencedCode",
        Justification = "Intentionally testing reflection-based JsonSerializer trimming behavior.")]
    [UnconditionalSuppressMessage("AotAnalysis", "IL3050:RequiresDynamicCode",
        Justification = "Primitive int and string converters do not require dynamic code generation.")]
    public static int Main()
    {
        if (JsonSerializer.Serialize(42) != "42")
        {
            return -1;
        }

        if (JsonSerializer.Deserialize<string>("\"hello\"") != "hello")
        {
            return -2;
        }

        ReadOnlySpan<string> expectedTrimmedConverterTypes =
        [
            "System.Text.Json.Serialization.Converters.FSharpTypeConverterFactory",
            "System.Text.Json.Serialization.Converters.FSharpListConverter`2",
            "System.Text.Json.Serialization.Converters.FSharpMapConverter`3",
            "System.Text.Json.Serialization.Converters.FSharpOptionConverter`2",
            "System.Text.Json.Serialization.Converters.FSharpSetConverter`2",
            "System.Text.Json.Serialization.Converters.FSharpUnionConverter`1",
            "System.Text.Json.Serialization.Converters.FSharpValueOptionConverter`2",
            "System.Text.Json.Serialization.Metadata.FSharpCoreReflectionProxy",
            "System.Text.Json.Serialization.Converters.BFloat16Converter",
            "System.Text.Json.Serialization.Converters.Decimal32Converter",
            "System.Text.Json.Serialization.Converters.Decimal64Converter",
            "System.Text.Json.Serialization.Converters.Decimal128Converter",
            "System.Text.Json.Serialization.Converters.UriConverter",
            "System.Text.Json.Serialization.Converters.StackOrQueueConverter`1",
        ];

        for (int i = 0; i < expectedTrimmedConverterTypes.Length; i++)
        {
            if (GetJsonType(expectedTrimmedConverterTypes[i]) is not null)
            {
                Console.WriteLine($"Expected type to be trimmed: {expectedTrimmedConverterTypes[i]}");
                return -(10 + i);
            }
        }

        // NativeAOT distinguishes NecessaryTypeSymbol (from CoreLib Int32.TryConvertFromChecked ldtoken typeof(Int128))
        // from ConstructedTypeSymbol, allowing Int128Converter/UInt128Converter/HalfConverter/DateOnlyConverter/TimeOnlyConverter
        // to be trimmed as well (whereas ILLink's MarkStep currently marks all referenced ValueTypes as instantiated).
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            ReadOnlySpan<string> expectedNativeAotTrimmedConverterTypes =
            [
                "System.Text.Json.Serialization.Converters.Int128Converter",
                "System.Text.Json.Serialization.Converters.UInt128Converter",
                "System.Text.Json.Serialization.Converters.HalfConverter",
                "System.Text.Json.Serialization.Converters.DateOnlyConverter",
                "System.Text.Json.Serialization.Converters.TimeOnlyConverter",
            ];

            for (int i = 0; i < expectedNativeAotTrimmedConverterTypes.Length; i++)
            {
                if (GetJsonType(expectedNativeAotTrimmedConverterTypes[i]) is not null)
                {
                    Console.WriteLine($"Expected type to be trimmed under NativeAOT: {expectedNativeAotTrimmedConverterTypes[i]}");
                    return -(40 + i);
                }
            }
        }

        if (GetExternalType("System.Collections.Stack, System.Collections.NonGeneric") is not null ||
            GetExternalType("System.Collections.Queue, System.Collections.NonGeneric") is not null)
        {
            Console.WriteLine("Expected System.Collections.Stack and System.Collections.Queue to be trimmed.");
            return -30;
        }

        return 100;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026:RequiresUnreferencedCode",
        Justification = "Used with non-constant strings to verify trimmer removed unused types.")]
    private static Type? GetJsonType(string name) =>
        typeof(JsonSerializer).Assembly.GetType(name, throwOnError: false);

    [MethodImpl(MethodImplOptions.NoInlining)]
    [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2057:TypeGetType",
        Justification = "Used with non-constant strings to verify trimmer removed unused types.")]
    private static Type? GetExternalType(string assemblyQualifiedName) =>
        Type.GetType(assemblyQualifiedName, throwOnError: false);
}
