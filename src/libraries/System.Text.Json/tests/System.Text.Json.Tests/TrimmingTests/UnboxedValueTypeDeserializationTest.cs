// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;

#nullable enable

internal static class Program
{
    // Intentionally never boxes or allocates Int128, UInt128, DateOnly, or Decimal128 in user code:
    // verifies that value-type converters are still discovered when types are only deserialized.
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties, typeof(Payload))]
    [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026:RequiresUnreferencedCode",
        Justification = "Intentionally testing reflection-based JsonSerializer value-type deserialization under trimming.")]
    [UnconditionalSuppressMessage("AotAnalysis", "IL3050:RequiresDynamicCode",
        Justification = "Intentionally testing value-type converter discovery under NativeAOT.")]
    public static int Main()
    {
        // 1. Generic Deserialize<Int128> without ever allocating or boxing Int128 in user code.
        Int128 i128 = JsonSerializer.Deserialize<Int128>("170141183460469231731687303715884105727");
        if ((ulong)(i128 >> 64) != 0x7FFF_FFFF_FFFF_FFFFUL || (ulong)i128 != 0xFFFF_FFFF_FFFF_FFFFUL)
        {
            return -1;
        }

        // 2. Generic Deserialize<DateOnly> without ever allocating or boxing DateOnly in user code.
        DateOnly date = JsonSerializer.Deserialize<DateOnly>("\"2026-12-17\"");
        if (date.Year != 2026 || date.Month != 12 || date.Day != 17)
        {
            return -2;
        }

        // 3. Non-generic Type-based Deserialize(string, typeof(UInt128)) and Deserialize(string, typeof(TimeOnly))
        // where user code never unboxes, allocates, or instantiates generics over those value types.
        object? boxedU128 = JsonSerializer.Deserialize("340282366920938463463374607431768211455", typeof(UInt128));
        if (boxedU128 is null || JsonSerializer.Serialize(boxedU128, typeof(UInt128)) != "340282366920938463463374607431768211455")
        {
            return -3;
        }

        object? boxedTime = JsonSerializer.Deserialize("\"14:30:00\"", typeof(TimeOnly));
        if (boxedTime is null || JsonSerializer.Serialize(boxedTime, typeof(TimeOnly)) != "\"14:30:00\"")
        {
            return -8;
        }

        // 4. Nullable<DateOnly> and POCO property of type Decimal128 (require dynamic code for MakeGenericType).
        if (RuntimeFeature.IsDynamicCodeSupported)
        {
            DateOnly? nullableDate = JsonSerializer.Deserialize<DateOnly?>("\"2026-12-17\"");
            if (!nullableDate.HasValue || nullableDate.GetValueOrDefault().Day != 17)
            {
                return -7;
            }

            Payload? payload = JsonSerializer.Deserialize<Payload>("{\"Amount\":42.5}");
            if (payload is null || (double)payload.Amount != 42.5)
            {
                return -4;
            }
        }

        // 5. Unrelated unused converters must still be trimmed.
        if (GetJsonType("System.Text.Json.Serialization.Converters.BFloat16Converter") is not null ||
            GetJsonType("System.Text.Json.Serialization.Converters.FSharpListConverter`2") is not null)
        {
            return -5;
        }

        if (!RuntimeFeature.IsDynamicCodeSupported &&
            GetJsonType("System.Text.Json.Serialization.Converters.HalfConverter") is not null)
        {
            return -6;
        }

        return 100;
    }

    private sealed class Payload
    {
        public Decimal128 Amount { get; set; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026:RequiresUnreferencedCode",
        Justification = "Used with non-constant strings to verify trimmer removed unused types.")]
    private static Type? GetJsonType(string name) =>
        typeof(JsonSerializer).Assembly.GetType(name, throwOnError: false);
}
