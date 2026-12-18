// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace System.Text.Json.Nodes;

internal abstract partial class JsonValue<TValue>
{
    private static JsonValueKind? DetermineValueKindCore(Type type)
    {
        if (type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(TimeSpan) ||
#if NET
            type == typeof(DateOnly) || type == typeof(TimeOnly) ||
#endif
            type == typeof(Guid) || type == typeof(Uri) || type == typeof(Version))
        {
            return JsonValueKind.String;
        }

#if NET
        if (type == typeof(Half) || type == typeof(UInt128) || type == typeof(Int128))
        {
            return JsonValueKind.Number;
        }
#endif
#if NET11_0_OR_GREATER
        if (type == typeof(System.Numerics.BFloat16) || type == typeof(System.Numerics.Decimal32) ||
            type == typeof(System.Numerics.Decimal64) || type == typeof(System.Numerics.Decimal128))
        {
            return JsonValueKind.Number;
        }
#endif
        return Type.GetTypeCode(type) switch
        {
            TypeCode.Boolean => JsonValueKind.Undefined, // Can vary depending on value.
            TypeCode.SByte => JsonValueKind.Number,
            TypeCode.Byte => JsonValueKind.Number,
            TypeCode.Int16 => JsonValueKind.Number,
            TypeCode.UInt16 => JsonValueKind.Number,
            TypeCode.Int32 => JsonValueKind.Number,
            TypeCode.UInt32 => JsonValueKind.Number,
            TypeCode.Int64 => JsonValueKind.Number,
            TypeCode.UInt64 => JsonValueKind.Number,
            TypeCode.Single => JsonValueKind.Number,
            TypeCode.Double => JsonValueKind.Number,
            TypeCode.Decimal => JsonValueKind.Number,
            TypeCode.String => JsonValueKind.String,
            TypeCode.Char => JsonValueKind.String,
            _ => null,
        };
    }
}
