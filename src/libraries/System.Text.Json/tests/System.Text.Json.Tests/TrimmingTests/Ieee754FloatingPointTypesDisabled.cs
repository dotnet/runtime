// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Numerics;
using System.Text.Json;

#nullable enable

public static class Program
{
    // Validates that the BFloat16 and Decimal32/64/128 converters are trimmed and the types are rejected when the
    // System.Text.Json.Serialization.Ieee754FloatingPointTypes.IsSupported feature switch is turned off.
    public static int Main()
    {
        try
        {
            JsonSerializer.Serialize(default(Decimal128));
            return -1;
        }
        catch (NotSupportedException)
        {
        }

        try
        {
            JsonSerializer.Deserialize<BFloat16>("1");
            return -2;
        }
        catch (NotSupportedException)
        {
        }

        // Other built-in types still work.
        if (JsonSerializer.Serialize(42) != "42")
        {
            return -3;
        }

        // The converter shared by these types should have been trimmed from the application.
        if (GetJsonType("System.Text.Json.Serialization.Converters.Ieee754FloatingPointConverter`1") != null)
        {
            return -4;
        }

        return 100;
    }

    // The intention of this method is to ensure the trimmer doesn't preserve the Type.
    private static Type? GetJsonType(string name) =>
        typeof(JsonSerializer).Assembly.GetType(name, throwOnError: false);
}
