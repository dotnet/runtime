// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Text.Json;

#nullable enable

public static class Program
{
    // Validates that the F# converters are trimmed when the
    // System.Text.Json.Serialization.FSharpTypes.IsSupported feature switch is turned off.
    public static int Main()
    {
        // The reflection resolver still handles other types, including collections.
        if (JsonSerializer.Serialize(new List<int> { 1, 2 }) != "[1,2]")
        {
            return -1;
        }

        if (GetJsonType("System.Text.Json.Serialization.Converters.FSharpTypeConverterFactory") != null)
        {
            return -2;
        }

        if (GetJsonType("System.Text.Json.Serialization.Metadata.FSharpCoreReflectionProxy") != null)
        {
            return -3;
        }

        return 100;
    }

    // The intention of this method is to ensure the trimmer doesn't preserve the Type.
    private static Type? GetJsonType(string name) =>
        typeof(JsonSerializer).Assembly.GetType(name, throwOnError: false);
}
