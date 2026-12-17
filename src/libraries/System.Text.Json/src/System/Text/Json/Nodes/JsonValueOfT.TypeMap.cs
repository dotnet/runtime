// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;

namespace System.Text.Json.Nodes;

#pragma warning disable CS3016 // Arrays as attribute arguments is not CLS-compliant
[UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026:RequiresUnreferencedCode",
    Justification = "TypeMapping.GetOrCreateExternalTypeMapping is handled by the trimmer and AOT compiler as an intrinsic.")]
internal sealed class JsonValueKindTypeMap
{
    [TypeMap("System.Boolean", typeof(bool))]
    private static JsonValueKind Boolean() => JsonValueKind.Undefined;

    [TypeMap("System.Byte", typeof(byte))]
    [TypeMap("System.SByte", typeof(sbyte))]
    [TypeMap("System.Int16", typeof(short))]
    [TypeMap("System.UInt16", typeof(ushort))]
    [TypeMap("System.Int32", typeof(int))]
    [TypeMap("System.UInt32", typeof(uint))]
    [TypeMap("System.Int64", typeof(long))]
    [TypeMap("System.UInt64", typeof(ulong))]
    [TypeMap("System.Single", typeof(float))]
    [TypeMap("System.Double", typeof(double))]
    [TypeMap("System.Decimal", typeof(decimal))]
    [TypeMap("System.Half", typeof(Half))]
    [TypeMap("System.Int128", typeof(Int128))]
    [TypeMap("System.UInt128", typeof(UInt128))]
    [TypeMap("System.Numerics.BFloat16", typeof(BFloat16))]
    [TypeMap("System.Numerics.Decimal32", typeof(Decimal32))]
    [TypeMap("System.Numerics.Decimal64", typeof(Decimal64))]
    [TypeMap("System.Numerics.Decimal128", typeof(Decimal128))]
    private static JsonValueKind Number() => JsonValueKind.Number;

    [TypeMap("System.String", typeof(string))]
    [TypeMap("System.Char", typeof(char))]
    [TypeMap("System.DateTime", typeof(DateTime))]
    [TypeMap("System.DateTimeOffset", typeof(DateTimeOffset))]
    [TypeMap("System.TimeSpan", typeof(TimeSpan))]
    [TypeMap("System.DateOnly", typeof(DateOnly))]
    [TypeMap("System.TimeOnly", typeof(TimeOnly))]
    [TypeMap("System.Guid", typeof(Guid))]
    [TypeMap("System.Uri", typeof(Uri))]
    [TypeMap("System.Version", typeof(Version))]
    private static JsonValueKind String() => JsonValueKind.String;

    internal static JsonValueKind? TryGetValueKind(Type type) =>
        type.FullName is string key &&
        TypeMapping.GetOrCreateExternalTypeMapping<JsonValueKindTypeMap, JsonValueKind>().TryGetValue(key, out JsonValueKind kind)
            ? kind
            : null;
}
#pragma warning restore CS3016
