// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json.Nodes;

namespace System.Text.Json.Serialization.Metadata;

public abstract partial class JsonPropertyInfo
{
    private static bool IsKnownNumberType(Type potentialNumberType)
    {
        return potentialNumberType == typeof(object) ||
            JsonValueKindTypeMap.TryGetValueKind(potentialNumberType) == JsonValueKind.Number;
    }
}
