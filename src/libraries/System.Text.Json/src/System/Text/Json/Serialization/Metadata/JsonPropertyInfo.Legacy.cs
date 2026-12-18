// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace System.Text.Json.Serialization.Metadata;

public abstract partial class JsonPropertyInfo
{
    private static bool IsKnownNumberType(Type potentialNumberType)
    {
        return potentialNumberType == typeof(byte) ||
            potentialNumberType == typeof(decimal) ||
            potentialNumberType == typeof(double) ||
            potentialNumberType == typeof(short) ||
            potentialNumberType == typeof(int) ||
            potentialNumberType == typeof(long) ||
            potentialNumberType == typeof(sbyte) ||
            potentialNumberType == typeof(float) ||
            potentialNumberType == typeof(ushort) ||
            potentialNumberType == typeof(uint) ||
            potentialNumberType == typeof(ulong) ||
#if NET
            potentialNumberType == typeof(Half) ||
            potentialNumberType == typeof(Int128) ||
            potentialNumberType == typeof(UInt128) ||
#endif
#if NET11_0_OR_GREATER
            potentialNumberType == typeof(System.Numerics.BFloat16) ||
            potentialNumberType == typeof(System.Numerics.Decimal32) ||
            potentialNumberType == typeof(System.Numerics.Decimal64) ||
            potentialNumberType == typeof(System.Numerics.Decimal128) ||
#endif
            potentialNumberType == typeof(object);
    }
}
