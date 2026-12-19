// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization.Metadata;

// Each entry's trim target is the type it converts, so trimming keeps a converter only when the app keeps that type.
[assembly: TypeMap<BuiltInConverterTypeMapGroup>("System.Numerics.BFloat16", typeof(BFloat16ConverterProvider), typeof(BFloat16))]
[assembly: TypeMap<BuiltInConverterTypeMapGroup>("System.Numerics.Decimal32", typeof(Decimal32ConverterProvider), typeof(Decimal32))]
[assembly: TypeMap<BuiltInConverterTypeMapGroup>("System.Numerics.Decimal64", typeof(Decimal64ConverterProvider), typeof(Decimal64))]
[assembly: TypeMap<BuiltInConverterTypeMapGroup>("System.Numerics.Decimal128", typeof(Decimal128ConverterProvider), typeof(Decimal128))]

namespace System.Text.Json.Serialization.Metadata
{
    public partial class DefaultJsonTypeInfoResolver
    {
        private static IReadOnlyDictionary<string, Type>? s_builtInConverterTypeMap;

        [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026:RequiresUnreferencedCode",
            Justification = "Each entry's trim target is the type it converts, so the entry is kept whenever that type can be passed in.")]
        [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2067:UnrecognizedReflectionPattern",
            Justification = "The providers are value types, which can be created without a constructor.")]
        private static bool TryGetBuiltInConverterFromTypeMap(Type typeToConvert, [NotNullWhen(true)] out JsonConverter? converter)
        {
            Debug.Assert(AppContextSwitchHelper.UseTypeMapForBuiltInConverters);
            converter = null;

            // Every entry is an IEEE 754 type. Checking the switch first also lets trimming remove the type map when
            // those types are disabled. Avoid creating the type map for types that can't be in it.
            if (!AppContextSwitchHelper.IsIeee754FloatingPointTypeSupportEnabled ||
                !typeToConvert.IsValueType ||
                typeToConvert.IsGenericType ||
                typeToConvert.Namespace != "System.Numerics" ||
                typeToConvert.FullName is not string typeName)
            {
                return false;
            }

            IReadOnlyDictionary<string, Type> typeMap = s_builtInConverterTypeMap ??= TypeMapping.GetOrCreateExternalTypeMapping<BuiltInConverterTypeMapGroup>();
            if (!typeMap.TryGetValue(typeName, out Type? providerType))
            {
                return false;
            }

            JsonConverter candidate = ((IBuiltInConverterProvider)RuntimeHelpers.GetUninitializedObject(providerType)).GetConverter();
            if (candidate.Type != typeToConvert)
            {
                return false;
            }

            converter = candidate;
            return true;
        }
    }

    internal sealed class BuiltInConverterTypeMapGroup;

    internal interface IBuiltInConverterProvider
    {
        JsonConverter GetConverter();
    }

    internal readonly struct BFloat16ConverterProvider : IBuiltInConverterProvider
    {
        public JsonConverter GetConverter() => JsonMetadataServices.BFloat16Converter;
    }

    internal readonly struct Decimal32ConverterProvider : IBuiltInConverterProvider
    {
        public JsonConverter GetConverter() => JsonMetadataServices.Decimal32Converter;
    }

    internal readonly struct Decimal64ConverterProvider : IBuiltInConverterProvider
    {
        public JsonConverter GetConverter() => JsonMetadataServices.Decimal64Converter;
    }

    internal readonly struct Decimal128ConverterProvider : IBuiltInConverterProvider
    {
        public JsonConverter GetConverter() => JsonMetadataServices.Decimal128Converter;
    }
}