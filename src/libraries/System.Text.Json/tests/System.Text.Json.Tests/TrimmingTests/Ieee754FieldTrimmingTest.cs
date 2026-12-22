// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

#nullable enable

public static class Program
{
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicFields, typeof(Payload))]
    public static int Main()
    {
        Assembly.SetEntryAssembly(null);

        const string Json = """{"Value":"1.5"}""";
        var options = new JsonSerializerOptions
        {
            IncludeFields = true,
            NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString
        };
        Payload? value = JsonSerializer.Deserialize<Payload>(Json, options);
        if (value is null || JsonSerializer.Serialize(value, options) != Json)
        {
            return -1;
        }

        foreach (string type in new[] { "System.Numerics.Decimal32", "System.Numerics.Decimal64", "System.Numerics.Decimal128" })
        {
            if (FindType(typeof(object).Assembly, type) is not null)
            {
                Console.WriteLine($"Unexpected retained type: {type}");
                return -2;
            }
        }

        if (Marshal.OffsetOf<LayoutProbe>(nameof(LayoutProbe.Flag)) != 4 || Marshal.SizeOf<LayoutProbe>() != 8)
        {
            return -3;
        }

        return 100;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type? FindType(Assembly assembly, string name) => assembly.GetType(name, throwOnError: false);

    public sealed class Payload
    {
        public BFloat16 Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LayoutProbe
    {
        public byte Tag;
        public bool Flag;
    }
}
