// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;

namespace System.Text.Json.Nodes;

internal abstract partial class JsonValue<TValue>
{
    private static JsonValueKind? DetermineValueKindCore(Type type) => JsonValueKindTypeMap.TryGetValueKind(type);
}

internal sealed class JsonValueKindTypeMap
{
    [TypeMapAssociation(typeof(bool))]
    private static JsonValueKind Boolean() => JsonValueKind.Undefined;

    [TypeMapAssociation(typeof(byte))]
    [TypeMapAssociation(typeof(sbyte))]
    [TypeMapAssociation(typeof(short))]
    [TypeMapAssociation(typeof(ushort))]
    [TypeMapAssociation(typeof(int))]
    [TypeMapAssociation(typeof(uint))]
    [TypeMapAssociation(typeof(long))]
    [TypeMapAssociation(typeof(ulong))]
    [TypeMapAssociation(typeof(float))]
    [TypeMapAssociation(typeof(double))]
    [TypeMapAssociation(typeof(decimal))]
    [TypeMapAssociation(typeof(Half))]
    [TypeMapAssociation(typeof(Int128))]
    [TypeMapAssociation(typeof(UInt128))]
    [TypeMapAssociation(typeof(BFloat16))]
    [TypeMapAssociation(typeof(Decimal32))]
    [TypeMapAssociation(typeof(Decimal64))]
    [TypeMapAssociation(typeof(Decimal128))]
    private static JsonValueKind Number() => JsonValueKind.Number;

    [TypeMapAssociation(typeof(string))]
    [TypeMapAssociation(typeof(char))]
    [TypeMapAssociation(typeof(DateTime))]
    [TypeMapAssociation(typeof(DateTimeOffset))]
    [TypeMapAssociation(typeof(TimeSpan))]
    [TypeMapAssociation(typeof(DateOnly))]
    [TypeMapAssociation(typeof(TimeOnly))]
    [TypeMapAssociation(typeof(Guid))]
    [TypeMapAssociation(typeof(Uri))]
    [TypeMapAssociation(typeof(Version))]
    private static JsonValueKind String() => JsonValueKind.String;

    [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026:RequiresUnreferencedCode",
        Justification = "TypeMapping.GetOrCreateProxyTypeMapping is handled by the trimmer and AOT compiler as an intrinsic.")]
    internal static JsonValueKind? TryGetValueKind(Type type) =>
        TypeMapping.GetOrCreateProxyTypeMapping<JsonValueKindTypeMap, JsonValueKind>().TryGetValue(type, out JsonValueKind kind)
            ? kind
            : null;
}
