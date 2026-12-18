// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json;

#nullable enable

internal static class Program
{
    // Intentionally never instantiates Stack or Queue or calls Push/Enqueue in user code:
    // verifies that deserializing into non-generic Stack and Queue works via the deserialization type map.
    [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026:RequiresUnreferencedCode",
        Justification = "Intentionally testing reflection-based JsonSerializer deserialization into Stack and Queue.")]
    [UnconditionalSuppressMessage("AotAnalysis", "IL3050:RequiresDynamicCode",
        Justification = "Non-generic Stack and Queue converters are instantiated directly without MakeGenericType.")]
    public static int Main()
    {
        Stack? stack = JsonSerializer.Deserialize<Stack>("[1,2,3]");
        if (stack is null || stack.Count != 3 || ((JsonElement)stack.Pop()!).GetInt32() != 3)
        {
            return -1;
        }

        if (JsonSerializer.Serialize(stack) != "[2,1]")
        {
            return -2;
        }

        Queue? queue = JsonSerializer.Deserialize<Queue>("[1,2,3]");
        if (queue is null || queue.Count != 3 || ((JsonElement)queue.Dequeue()!).GetInt32() != 1)
        {
            return -3;
        }

        if (JsonSerializer.Serialize(queue) != "[2,3]")
        {
            return -4;
        }

        if (GetJsonType("System.Text.Json.Serialization.Converters.Decimal128Converter") is not null ||
            GetJsonType("System.Text.Json.Serialization.Converters.FSharpListConverter`2") is not null)
        {
            return -5;
        }

        if (!RuntimeFeature.IsDynamicCodeSupported &&
            (GetJsonType("System.Text.Json.Serialization.Converters.Int128Converter") is not null ||
             GetJsonType("System.Text.Json.Serialization.Converters.UInt128Converter") is not null))
        {
            return -6;
        }

        return 100;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026:RequiresUnreferencedCode",
        Justification = "Used with non-constant strings to verify trimmer removed unused types.")]
    private static Type? GetJsonType(string name) =>
        typeof(JsonSerializer).Assembly.GetType(name, throwOnError: false);
}
