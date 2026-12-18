// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization.Metadata;

namespace System.Text.Json;

public static partial class JsonSerializer
{
    [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026:RequiresUnreferencedCode",
        Justification = "Caller GetTypeInfoForDeserialization is marked RequiresUnreferencedCode.")]
    [UnconditionalSuppressMessage("AotAnalysis", "IL3050:RequiresDynamicCode",
        Justification = "Caller GetTypeInfoForDeserialization is marked RequiresDynamicCode.")]
    static partial void OnDeserializationRequested() => DefaultJsonTypeInfoResolver.EnableDeserialization();
}
