// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Numerics;
using System.Text.Json;

#nullable enable

public static class Program
{
    // Validates that, with the System.Text.Json.Serialization.UseTypeMapForBuiltInConverters feature switch turned on,
    // the reflection resolver still finds the converters for types the app uses, and trimming removes the rest.
    public static int Main()
    {
        if (JsonSerializer.Serialize((BFloat16)1.5f) != "1.5")
        {
            return -1;
        }

        if (JsonSerializer.Deserialize<BFloat16>("1.5") != (BFloat16)1.5f)
        {
            return -2;
        }

        if (GetJsonType("System.Text.Json.Serialization.Metadata.BFloat16ConverterProvider") is null)
        {
            return -3;
        }

        // The converters for types the app doesn't use should have been trimmed.
        if (GetJsonType("System.Text.Json.Serialization.Metadata.Decimal32ConverterProvider") is not null)
        {
            return -4;
        }

        if (GetJsonType("System.Text.Json.Serialization.Metadata.Decimal64ConverterProvider") is not null)
        {
            return -5;
        }

        if (GetJsonType("System.Text.Json.Serialization.Metadata.Decimal128ConverterProvider") is not null)
        {
            return -6;
        }

        return 100;
    }

    // The intention of this method is to ensure the trimmer doesn't preserve the Type.
    private static Type? GetJsonType(string name) =>
        typeof(JsonSerializer).Assembly.GetType(name, throwOnError: false);
}