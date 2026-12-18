// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text.Json.Nodes;
using System.Text.Json.Reflection;
using System.Text.Json.Serialization.Converters;
using System.Threading;

namespace System.Text.Json.Serialization.Metadata;

internal enum ConverterPriority : byte
{
    Simple = 1,
    Unsupported = 2,
    Nullable = 3,
    Enum = 4,
    JsonNode = 5,
    FSharp = 6,
    Memory = 7,
    IAsyncEnumerable = 8,
    Array = 9,
    ListOfT = 10,
    DictionaryOfTKeyTValue = 11,
    ImmutableDictionary = 12,
    IDictionaryOfTKeyTValue = 13,
    IReadOnlyDictionaryOfTKeyTValue = 14,
    ImmutableEnumerable = 15,
    IListOfT = 16,
    ISetOfT = 17,
    IReadOnlySetOfT = 18,
    ICollectionOfT = 19,
    StackOfT = 20,
    QueueOfT = 21,
    ConcurrentStackOfT = 22,
    ConcurrentQueueOfT = 23,
    IEnumerableOfT = 24,
    IDictionary = 25,
    IList = 26,
    StackOrQueue = 27,
    IEnumerable = 28,
    Union = 29,
    None = byte.MaxValue,
}

[Flags]
internal enum ConverterMatchFlags : byte
{
    Exact = 1,
    BaseType = 2,
    Interface = 4,
    Attribute = 8,
    ExactOrBase = Exact | BaseType,
    ExactOrInterface = Exact | Interface,
}

// Uses unmanaged function pointers instead of Delegate instances so NativeAOT's TypePreinit can evaluate
// the [TypeMapAssociation] entry methods at compile time and emit the table directly into read-only data
// without heap allocations or runtime wrapper stubs.
internal readonly struct JsonSerializationProvider
{
    public readonly delegate*<Type, Type, JsonSerializerOptions, JsonConverter?> CreateConverter;
    public readonly ConverterPriority Priority;
    public readonly ConverterMatchFlags MatchFlags;
    public readonly bool IsSimpleConverter;

    public JsonSerializationProvider(
        delegate*<Type, Type, JsonSerializerOptions, JsonConverter?> createConverter,
        ConverterPriority priority = ConverterPriority.Simple,
        ConverterMatchFlags matchFlags = ConverterMatchFlags.Exact,
        bool isSimpleConverter = false)
    {
        CreateConverter = createConverter;
        Priority = priority;
        MatchFlags = matchFlags;
        IsSimpleConverter = isSimpleConverter;
    }
}

// Uses unmanaged function pointers instead of Delegate instances so NativeAOT's TypePreinit can evaluate
// the [TypeMap] entry methods at compile time and emit the table directly into read-only data.
internal readonly struct JsonDeserializationProvider
{
    public readonly delegate*<Type, Type, JsonSerializerOptions, JsonConverter?> CreateConverter;
    public readonly delegate*<JsonTypeInfo, JsonSerializerOptions, void> ConfigureDeserialization;
    public readonly ConverterPriority Priority;
    public readonly ConverterMatchFlags MatchFlags;
    public readonly bool IsSimpleConverter;

    public JsonDeserializationProvider(
        delegate*<Type, Type, JsonSerializerOptions, JsonConverter?> createConverter,
        ConverterPriority priority = ConverterPriority.Simple,
        ConverterMatchFlags matchFlags = ConverterMatchFlags.Exact,
        bool isSimpleConverter = false,
        delegate*<JsonTypeInfo, JsonSerializerOptions, void> configureDeserialization = null)
    {
        CreateConverter = createConverter;
        ConfigureDeserialization = configureDeserialization;
        Priority = priority;
        MatchFlags = matchFlags;
        IsSimpleConverter = isSimpleConverter;
    }
}

public partial class DefaultJsonTypeInfoResolver
{
    // These hooks stay null until DefaultJsonTypeInfoResolver / reflection deserialization are actually entered,
    // preventing ILLink and NativeAOT from rooting JsonSerializationTypeMap in source-gen-only apps (via
    // JsonConverter<T> -> TryGetDefaultSimpleConverter) or JsonDeserializationTypeMap in serialize-only apps.
    // Function pointers are used instead of Delegate instances to avoid custom delegate types (for `out` parameters),
    // heap allocations, and Delegate reflection/GC static overhead on hot lookup paths.
    private static delegate*<Type, out JsonConverter?, bool> s_tryGetDefaultSimpleConverter;
    private static delegate*<Type, JsonSerializerOptions, out delegate*<JsonTypeInfo, JsonSerializerOptions, void>, JsonConverter?> s_deserializationLookup;
    private static ObjectConverterFactory? s_defaultObjectConverterFactory;

    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    private static JsonTypeInfo CreateJsonTypeInfo(Type type, JsonSerializerOptions options)
    {
        JsonConverter converter = GetConverterForType(type, options, resolveJsonConverterAttribute: true, out delegate*<JsonTypeInfo, JsonSerializerOptions, void> configureDeserialization);
        JsonTypeInfo typeInfo = CreateTypeInfoCore(type, converter, options);

        if (configureDeserialization != null)
        {
            typeInfo._isDeserializationConfigured = true;
            unsafe
            {
                configureDeserialization(typeInfo, options);
            }
        }
        else if (s_deserializationLookup != null)
        {
            typeInfo._isDeserializationConfigured = true;
        }

        return typeInfo;
    }

    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter GetConverterForType(Type typeToConvert, JsonSerializerOptions options, bool resolveJsonConverterAttribute = true) =>
        GetConverterForType(typeToConvert, options, resolveJsonConverterAttribute, out _);

    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    private static JsonConverter GetConverterForType(
        Type typeToConvert,
        JsonSerializerOptions options,
        bool resolveJsonConverterAttribute,
        out delegate*<JsonTypeInfo, JsonSerializerOptions, void> configureDeserialization)
    {
        configureDeserialization = null;

        // Priority 1: Attempt to get custom converter from the Converters list.
        JsonConverter? converter = options.GetConverterFromList(typeToConvert);

        // Priority 2: Attempt to get converter from [JsonConverter] on the type being converted.
        if (resolveJsonConverterAttribute && converter is null)
        {
            JsonConverterAttribute? converterAttribute = typeToConvert.GetUniqueCustomAttribute<JsonConverterAttribute>(inherit: false);
            if (converterAttribute is not null)
            {
                converter = GetConverterFromAttribute(converterAttribute, typeToConvert: typeToConvert, memberInfo: null, options);
            }
        }

        // Priority 3: Query the built-in converters.
        converter ??= GetBuiltInConverter(typeToConvert, options, out configureDeserialization);

        // Expand if factory converter & validate.
        converter = options.ExpandConverterFactory(converter, typeToConvert);
        if (!converter.Type!.IsInSubtypeRelationshipWith(typeToConvert))
        {
            ThrowHelper.ThrowInvalidOperationException_SerializationConverterNotCompatible(converter.GetType(), typeToConvert);
        }

        JsonSerializerOptions.CheckConverterNullabilityIsSameAsPropertyType(converter, typeToConvert);
        return converter;
    }

    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static void EnableDeserialization()
    {
        s_deserializationLookup = &TryResolveFromDeserializationMap;
    }

    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static void EnsureDeserializationConfigured(JsonTypeInfo typeInfo)
    {
        EnableDeserialization();

        if (typeInfo._isDeserializationConfigured)
        {
            return;
        }

        typeInfo._isDeserializationConfigured = true;
        if (!typeInfo.Converter.IsInternalConverter)
        {
            return;
        }

        delegate*<JsonTypeInfo, JsonSerializerOptions, void> configureDeserialization = GetDeserializationConfigurator(typeInfo.Type);
        if (configureDeserialization != null)
        {
            unsafe
            {
                configureDeserialization(typeInfo, typeInfo.Options);
            }
        }
    }

    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    private static delegate*<JsonTypeInfo, JsonSerializerOptions, void> GetDeserializationConfigurator(Type typeToConvert)
    {
        IReadOnlyDictionary<string, JsonDeserializationProvider> map =
            TypeMapping.GetOrCreateExternalTypeMapping<JsonDeserializationTypeMap, JsonDeserializationProvider>();

        if (GetExternalExactKey(typeToConvert) is string exactKey &&
            map.TryGetValue(exactKey, out JsonDeserializationProvider exactProvider) &&
            (exactProvider.MatchFlags & ConverterMatchFlags.Exact) != 0)
        {
            return exactProvider.ConfigureDeserialization;
        }

        if (typeToConvert.IsEnum || typeToConvert.IsArray)
        {
            return null;
        }

        if (typeToConvert.IsGenericType &&
            typeToConvert.GetGenericTypeDefinition().FullName is string genericKey &&
            map.TryGetValue(genericKey, out JsonDeserializationProvider genericProvider) &&
            (genericProvider.MatchFlags & ConverterMatchFlags.Exact) != 0)
        {
            return genericProvider.ConfigureDeserialization;
        }

        ConverterPriority bestPriority = ConverterPriority.None;
        delegate*<JsonTypeInfo, JsonSerializerOptions, void> bestConfigurator = null;

        for (Type? baseType = typeToConvert.BaseType;
            baseType is not null && baseType != typeof(object) && baseType != typeof(ValueType);
            baseType = baseType.BaseType)
        {
            string? key = baseType.IsGenericType ? baseType.GetGenericTypeDefinition().FullName : baseType.FullName;
            if (key is not null &&
                map.TryGetValue(key, out JsonDeserializationProvider candidate) &&
                (candidate.MatchFlags & ConverterMatchFlags.BaseType) != 0 &&
                candidate.Priority < bestPriority)
            {
                bestPriority = candidate.Priority;
                bestConfigurator = candidate.ConfigureDeserialization;
            }
        }

        foreach (Type iface in typeToConvert.GetInterfaces())
        {
            string? key = (iface.IsGenericType ? iface.GetGenericTypeDefinition() : iface).FullName;
            if (key is not null &&
                map.TryGetValue(key, out JsonDeserializationProvider candidate) &&
                (candidate.MatchFlags & ConverterMatchFlags.Interface) != 0 &&
                candidate.Priority < bestPriority)
            {
                bestPriority = candidate.Priority;
                bestConfigurator = candidate.ConfigureDeserialization;
            }
        }

        return bestConfigurator;
    }

    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    private static JsonConverter GetBuiltInConverter(
        Type typeToConvert,
        JsonSerializerOptions options,
        out delegate*<JsonTypeInfo, JsonSerializerOptions, void> configureDeserialization)
    {
        s_tryGetDefaultSimpleConverter = &TryGetDefaultSimpleConverterCore;
        configureDeserialization = null;

        delegate*<Type, JsonSerializerOptions, out delegate*<JsonTypeInfo, JsonSerializerOptions, void>, JsonConverter?> deserializationLookup = s_deserializationLookup;
        if (deserializationLookup != null)
        {
            JsonConverter? deserializationConverter;
            unsafe
            {
                deserializationConverter = deserializationLookup(typeToConvert, options, out configureDeserialization);
            }
            if (deserializationConverter is not null)
            {
                return deserializationConverter;
            }
        }

        JsonConverter? serializationConverter = TryResolveFromSerializationMap(typeToConvert, options);
        if (serializationConverter is not null)
        {
            return serializationConverter;
        }

        ObjectConverterFactory objectFactory = LazyInitializer.EnsureInitialized(
            ref s_defaultObjectConverterFactory,
            static () => new ObjectConverterFactory())!;
        return objectFactory.CreateConverter(typeToConvert, options);
    }

    internal static bool TryGetDefaultSimpleConverter(Type typeToConvert, [NotNullWhen(true)] out JsonConverter? converter)
    {
        delegate*<Type, out JsonConverter?, bool> lookup = s_tryGetDefaultSimpleConverter;
        if (lookup == null)
        {
            converter = null;
            return false;
        }

        unsafe
        {
            return lookup(typeToConvert, out converter);
        }
    }

    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    private static bool TryGetDefaultSimpleConverterCore(Type typeToConvert, [NotNullWhen(true)] out JsonConverter? converter)
    {
        IReadOnlyDictionary<Type, JsonSerializationProvider> serializationMap =
            TypeMapping.GetOrCreateProxyTypeMapping<JsonSerializationTypeMap, JsonSerializationProvider>();
        if (serializationMap.TryGetValue(typeToConvert, out JsonSerializationProvider serProvider) && serProvider.IsSimpleConverter)
        {
            unsafe
            {
                converter = serProvider.CreateConverter(typeToConvert, typeToConvert, JsonSerializerOptions.Default);
            }
            return converter is not null;
        }

        if (!typeToConvert.IsValueType && s_deserializationLookup != null && GetExternalExactKey(typeToConvert) is string key)
        {
            IReadOnlyDictionary<string, JsonDeserializationProvider> deserializationMap =
                TypeMapping.GetOrCreateExternalTypeMapping<JsonDeserializationTypeMap, JsonDeserializationProvider>();
            if (deserializationMap.TryGetValue(key, out JsonDeserializationProvider deserProvider) && deserProvider.IsSimpleConverter)
            {
                unsafe
                {
                    converter = deserProvider.CreateConverter(typeToConvert, typeToConvert, JsonSerializerOptions.Default);
                }
                return converter is not null;
            }
        }

        converter = null;
        return false;
    }

    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    private static JsonConverter? TryResolveFromSerializationMap(Type typeToConvert, JsonSerializerOptions options)
    {
        IReadOnlyDictionary<Type, JsonSerializationProvider> map =
            TypeMapping.GetOrCreateProxyTypeMapping<JsonSerializationTypeMap, JsonSerializationProvider>();

        // 1. Exact non-generic or closed-generic match (e.g. primitives, Int128, Memory<byte>, Stack, Queue, IList, etc.)
        if (map.TryGetValue(typeToConvert, out JsonSerializationProvider exactProvider) &&
            (exactProvider.MatchFlags & ConverterMatchFlags.Exact) != 0)
        {
            JsonConverter? converter;
            unsafe
            {
                converter = exactProvider.CreateConverter(typeToConvert, typeToConvert, options);
            }
            if (converter is not null)
            {
                return converter;
            }
        }

        // 2. Structural enum check (before generic/collection/object checks).
        if (typeToConvert.IsEnum)
        {
            return EnumConverterFactory.Create(typeToConvert, EnumConverterOptions.AllowNumbers, namingPolicy: null, options);
        }

        // 3. Exact open-generic definition match (e.g. Nullable<>, FSharpOption<>, Memory<>, List<>, ImmutableList<>, etc.)
        if (typeToConvert.IsGenericType)
        {
            Type genericDef = typeToConvert.GetGenericTypeDefinition();
            if (map.TryGetValue(genericDef, out JsonSerializationProvider genericProvider) &&
                (genericProvider.MatchFlags & ConverterMatchFlags.Exact) != 0)
            {
                JsonConverter? converter;
                unsafe
                {
                    converter = genericProvider.CreateConverter(typeToConvert, typeToConvert, options);
                }
                if (converter is not null)
                {
                    return converter;
                }
            }
        }

        // 4. Structural array check (byte[] was already matched in step 1).
        if (typeToConvert.IsArray)
        {
            return CreateArrayConverter(typeToConvert);
        }

        // 5. Walk base types, interfaces, and custom attributes, picking the highest-precedence (lowest ConverterPriority) match.
        ConverterPriority bestPriority = ConverterPriority.None;
        JsonSerializationProvider bestProvider = default;
        Type? bestMatchedType = null;
        JsonConverter? prebuiltConverter = null;

        for (Type? baseType = typeToConvert.BaseType;
            baseType is not null && baseType != typeof(object) && baseType != typeof(ValueType);
            baseType = baseType.BaseType)
        {
            if (map.TryGetValue(baseType, out JsonSerializationProvider baseCandidate) &&
                (baseCandidate.MatchFlags & ConverterMatchFlags.BaseType) != 0 &&
                baseCandidate.Priority < bestPriority)
            {
                bestPriority = baseCandidate.Priority;
                bestProvider = baseCandidate;
                bestMatchedType = baseType;
            }

            if (baseType.IsGenericType)
            {
                Type baseGenericDef = baseType.GetGenericTypeDefinition();
                if (map.TryGetValue(baseGenericDef, out JsonSerializationProvider baseGenericCandidate) &&
                    (baseGenericCandidate.MatchFlags & ConverterMatchFlags.BaseType) != 0 &&
                    baseGenericCandidate.Priority < bestPriority)
                {
                    bestPriority = baseGenericCandidate.Priority;
                    bestProvider = baseGenericCandidate;
                    bestMatchedType = baseType;
                }
            }
        }

        foreach (Type iface in typeToConvert.GetInterfaces())
        {
            Type lookupIface = iface.IsGenericType ? iface.GetGenericTypeDefinition() : iface;
            if (map.TryGetValue(lookupIface, out JsonSerializationProvider ifaceCandidate) &&
                (ifaceCandidate.MatchFlags & ConverterMatchFlags.Interface) != 0 &&
                ifaceCandidate.Priority < bestPriority)
            {
                bestPriority = ifaceCandidate.Priority;
                bestProvider = ifaceCandidate;
                bestMatchedType = iface;
            }
        }

        // Custom attribute markers (F# [CompilationMapping] at priority FSharp, C# [Union] at priority Union).
        if (bestPriority > ConverterPriority.FSharp)
        {
            for (Type? attrTarget = typeToConvert;
                attrTarget is not null && attrTarget != typeof(object) && attrTarget != typeof(ValueType);
                attrTarget = attrTarget.BaseType)
            {
                foreach (CustomAttributeData attrData in attrTarget.GetCustomAttributesData())
                {
                    Type attrType = attrData.AttributeType;
                    if (map.TryGetValue(attrType, out JsonSerializationProvider attrCandidate) &&
                        (attrCandidate.MatchFlags & ConverterMatchFlags.Attribute) != 0 &&
                        attrCandidate.Priority < bestPriority)
                    {
                        // Attribute markers (e.g. [CompilationMapping(ObjectType)]) may decline non-record/non-union types.
                        if (attrTarget != typeToConvert && attrType.FullName == "System.Runtime.CompilerServices.UnionAttribute")
                        {
                            // [Union] is Inherited = false; only check it on typeToConvert itself.
                            continue;
                        }

                        JsonConverter? candidateConverter;
                        unsafe
                        {
                            candidateConverter = attrCandidate.CreateConverter(typeToConvert, attrType, options);
                        }
                        if (candidateConverter is not null)
                        {
                            bestPriority = attrCandidate.Priority;
                            bestProvider = default;
                            bestMatchedType = null;
                            prebuiltConverter = candidateConverter;
                        }
                    }
                }
            }
        }

        if (prebuiltConverter is not null)
        {
            return prebuiltConverter;
        }

        if (bestProvider.CreateConverter != null)
        {
            unsafe
            {
                return bestProvider.CreateConverter(typeToConvert, bestMatchedType!, options);
            }
        }

        return null;
    }

    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    private static JsonConverter? TryResolveFromDeserializationMap(
        Type typeToConvert,
        JsonSerializerOptions options,
        out delegate*<JsonTypeInfo, JsonSerializerOptions, void> configureDeserialization)
    {
        configureDeserialization = null;
        IReadOnlyDictionary<string, JsonDeserializationProvider> map =
            TypeMapping.GetOrCreateExternalTypeMapping<JsonDeserializationTypeMap, JsonDeserializationProvider>();

        // 1. Exact non-generic or closed-generic match (e.g. primitives, Int128, Memory<byte>, Stack, Queue, Uri, etc.)
        if (GetExternalExactKey(typeToConvert) is string exactKey &&
            map.TryGetValue(exactKey, out JsonDeserializationProvider exactProvider) &&
            (exactProvider.MatchFlags & ConverterMatchFlags.Exact) != 0)
        {
            JsonConverter? converter;
            unsafe
            {
                converter = exactProvider.CreateConverter(typeToConvert, typeToConvert, options);
            }
            if (converter is not null)
            {
                configureDeserialization = exactProvider.ConfigureDeserialization;
                return converter;
            }
        }

        // 2. Structural enum check.
        if (typeToConvert.IsEnum)
        {
            return EnumConverterFactory.Create(typeToConvert, EnumConverterOptions.AllowNumbers, namingPolicy: null, options);
        }

        // 3. Exact open-generic definition match.
        if (typeToConvert.IsGenericType)
        {
            Type genericDef = typeToConvert.GetGenericTypeDefinition();
            if (genericDef.FullName is string genericKey &&
                map.TryGetValue(genericKey, out JsonDeserializationProvider genericProvider) &&
                (genericProvider.MatchFlags & ConverterMatchFlags.Exact) != 0)
            {
                JsonConverter? converter;
                unsafe
                {
                    converter = genericProvider.CreateConverter(typeToConvert, typeToConvert, options);
                }
                if (converter is not null)
                {
                    configureDeserialization = genericProvider.ConfigureDeserialization;
                    return converter;
                }
            }
        }

        // 4. Structural array check.
        if (typeToConvert.IsArray)
        {
            return CreateArrayConverter(typeToConvert);
        }

        // 5. Walk base types, interfaces, and custom attributes.
        ConverterPriority bestPriority = ConverterPriority.None;
        JsonDeserializationProvider bestProvider = default;
        Type? bestMatchedType = null;
        JsonConverter? prebuiltConverter = null;

        for (Type? baseType = typeToConvert.BaseType;
            baseType is not null && baseType != typeof(object) && baseType != typeof(ValueType);
            baseType = baseType.BaseType)
        {
            if (!baseType.IsGenericType &&
                baseType.FullName is string baseKey &&
                map.TryGetValue(baseKey, out JsonDeserializationProvider baseCandidate) &&
                (baseCandidate.MatchFlags & ConverterMatchFlags.BaseType) != 0 &&
                baseCandidate.Priority < bestPriority)
            {
                bestPriority = baseCandidate.Priority;
                bestProvider = baseCandidate;
                bestMatchedType = baseType;
            }
            else if (baseType.IsGenericType &&
                baseType.GetGenericTypeDefinition().FullName is string baseGenericKey &&
                map.TryGetValue(baseGenericKey, out JsonDeserializationProvider baseGenericCandidate) &&
                (baseGenericCandidate.MatchFlags & ConverterMatchFlags.BaseType) != 0 &&
                baseGenericCandidate.Priority < bestPriority)
            {
                bestPriority = baseGenericCandidate.Priority;
                bestProvider = baseGenericCandidate;
                bestMatchedType = baseType;
            }
        }

        foreach (Type iface in typeToConvert.GetInterfaces())
        {
            Type lookupIface = iface.IsGenericType ? iface.GetGenericTypeDefinition() : iface;
            if (lookupIface.FullName is string ifaceKey &&
                map.TryGetValue(ifaceKey, out JsonDeserializationProvider ifaceCandidate) &&
                (ifaceCandidate.MatchFlags & ConverterMatchFlags.Interface) != 0 &&
                ifaceCandidate.Priority < bestPriority)
            {
                bestPriority = ifaceCandidate.Priority;
                bestProvider = ifaceCandidate;
                bestMatchedType = iface;
            }
        }

        if (bestPriority > ConverterPriority.FSharp)
        {
            for (Type? attrTarget = typeToConvert;
                attrTarget is not null && attrTarget != typeof(object) && attrTarget != typeof(ValueType);
                attrTarget = attrTarget.BaseType)
            {
                foreach (CustomAttributeData attrData in attrTarget.GetCustomAttributesData())
                {
                    Type attrType = attrData.AttributeType;
                    if (attrType.FullName is string attrKey &&
                        map.TryGetValue(attrKey, out JsonDeserializationProvider attrCandidate) &&
                        (attrCandidate.MatchFlags & ConverterMatchFlags.Attribute) != 0 &&
                        attrCandidate.Priority < bestPriority)
                    {
                        if (attrTarget != typeToConvert && attrKey == "System.Runtime.CompilerServices.UnionAttribute")
                        {
                            continue;
                        }

                        JsonConverter? candidateConverter;
                        unsafe
                        {
                            candidateConverter = attrCandidate.CreateConverter(typeToConvert, attrType, options);
                        }
                        if (candidateConverter is not null)
                        {
                            bestPriority = attrCandidate.Priority;
                            configureDeserialization = attrCandidate.ConfigureDeserialization;
                            bestProvider = default;
                            bestMatchedType = null;
                            prebuiltConverter = candidateConverter;
                        }
                    }
                }
            }
        }

        if (prebuiltConverter is not null)
        {
            return prebuiltConverter;
        }

        if (bestProvider.CreateConverter != null)
        {
            JsonConverter? resolved;
            unsafe
            {
                resolved = bestProvider.CreateConverter(typeToConvert, bestMatchedType!, options);
            }
            if (resolved is not null)
            {
                configureDeserialization = bestProvider.ConfigureDeserialization;
                return resolved;
            }
        }

        return null;
    }

    private static string? GetExternalExactKey(Type type)
    {
        if (!type.IsGenericType)
        {
            return type.FullName;
        }

        // Closed generic simple converters: Memory<byte> and ReadOnlyMemory<byte>.
        if (!type.IsGenericTypeDefinition)
        {
            Type[] genericArgs = type.GetGenericArguments();
            if (genericArgs.Length == 1 && genericArgs[0] == typeof(byte))
            {
                string? defName = type.GetGenericTypeDefinition().FullName;
                if (defName == "System.Memory`1")
                {
                    return "System.Memory`1[System.Byte]";
                }

                if (defName == "System.ReadOnlyMemory`1")
                {
                    return "System.ReadOnlyMemory`1[System.Byte]";
                }
            }

            return null;
        }

        return type.FullName;
    }

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    private static JsonConverter CreateArrayConverter(Type typeToConvert)
    {
        if (typeToConvert.GetArrayRank() > 1)
        {
            return UnsupportedTypeConverterFactory.CreateUnsupportedConverterForType(typeToConvert);
        }

        Type elementType = typeToConvert.GetElementType()!;
        JsonTypeInfo.ValidateType(elementType);
        Type converterType = typeof(ArrayConverter<,>).MakeGenericType(typeToConvert, elementType);
        return (JsonConverter)Activator.CreateInstance(converterType)!;
    }
}

internal class JsonConverterTypeMapHelpers
{
    private static ObjectConverterFactory? s_fsharpRecordConverterFactory;
    private static IDictionaryConverter<IDictionary>? s_converterForIDictionary;
    private static IListConverter<IList>? s_converterForIList;
    private static IEnumerableConverter<IEnumerable>? s_converterForIEnumerable;

    // --- Simple Converter Factory Helpers ---

    internal static JsonConverter? CreateBooleanConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.BooleanConverter;
    internal static JsonConverter? CreateByteConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.ByteConverter;
    internal static JsonConverter? CreateByteArrayConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.ByteArrayConverter;
    internal static JsonConverter? CreateCharConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.CharConverter;
    internal static JsonConverter? CreateDateTimeConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.DateTimeConverter;
    internal static JsonConverter? CreateDateTimeOffsetConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.DateTimeOffsetConverter;
    internal static JsonConverter? CreateDateOnlyConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.DateOnlyConverter;
    internal static JsonConverter? CreateTimeOnlyConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.TimeOnlyConverter;
    internal static JsonConverter? CreateHalfConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.HalfConverter;
    internal static JsonConverter? CreateDoubleConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.DoubleConverter;
    internal static JsonConverter? CreateDecimalConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.DecimalConverter;
    internal static JsonConverter? CreateGuidConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.GuidConverter;
    internal static JsonConverter? CreateInt16Converter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.Int16Converter;
    internal static JsonConverter? CreateInt32Converter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.Int32Converter;
    internal static JsonConverter? CreateInt64Converter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.Int64Converter;
    internal static JsonConverter? CreateJsonElementConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.JsonElementConverter;
    internal static JsonConverter? CreateJsonDocumentConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.JsonDocumentConverter;
    internal static JsonConverter? CreateMemoryByteConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.MemoryByteConverter;
    internal static JsonConverter? CreateReadOnlyMemoryByteConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.ReadOnlyMemoryByteConverter;
    internal static JsonConverter? CreateObjectSimpleConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.ObjectConverter;
    internal static JsonConverter? CreateSByteConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.SByteConverter;
    internal static JsonConverter? CreateSingleConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.SingleConverter;
    internal static JsonConverter? CreateStringConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.StringConverter;
    internal static JsonConverter? CreateTimeSpanConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.TimeSpanConverter;
    internal static JsonConverter? CreateUInt16Converter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.UInt16Converter;
    internal static JsonConverter? CreateUInt32Converter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.UInt32Converter;
    internal static JsonConverter? CreateUInt64Converter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.UInt64Converter;
    internal static JsonConverter? CreateInt128Converter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.Int128Converter;
    internal static JsonConverter? CreateUInt128Converter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.UInt128Converter;
    internal static JsonConverter? CreateBFloat16Converter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.BFloat16Converter;
    internal static JsonConverter? CreateDecimal32Converter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.Decimal32Converter;
    internal static JsonConverter? CreateDecimal64Converter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.Decimal64Converter;
    internal static JsonConverter? CreateDecimal128Converter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.Decimal128Converter;
    internal static JsonConverter? CreateUriConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.UriConverter;
    internal static JsonConverter? CreateVersionConverter(Type _, Type __, JsonSerializerOptions ___) => JsonMetadataServices.VersionConverter;

    // --- Unsupported, Nullable, JsonNode, Memory, Union Helpers ---

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateUnsupportedConverter(Type typeToConvert, Type matchedType, JsonSerializerOptions _) =>
        matchedType.IsAssignableFrom(typeToConvert)
            ? UnsupportedTypeConverterFactory.CreateUnsupportedConverterForType(typeToConvert)
            : null;

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateNullableConverter(Type typeToConvert, Type _, JsonSerializerOptions options)
    {
        Type valueTypeToConvert = typeToConvert.GetGenericArguments()[0];
        JsonConverter valueConverter = options.GetConverterInternal(valueTypeToConvert);

        if (!valueConverter.Type!.IsValueType && valueTypeToConvert.IsValueType)
        {
            return valueConverter;
        }

        return NullableConverterFactory.CreateValueConverter(valueTypeToConvert, valueConverter);
    }

    internal static JsonConverter? CreateJsonValueConverter(Type typeToConvert, Type _, JsonSerializerOptions __) =>
        typeof(JsonValue).IsAssignableFrom(typeToConvert) ? JsonMetadataServices.JsonValueConverter : null;

    internal static JsonConverter? CreateJsonObjectConverter(Type typeToConvert, Type _, JsonSerializerOptions __) =>
        typeToConvert == typeof(JsonObject) ? JsonMetadataServices.JsonObjectConverter : null;

    internal static JsonConverter? CreateJsonArrayConverter(Type typeToConvert, Type _, JsonSerializerOptions __) =>
        typeToConvert == typeof(JsonArray) ? JsonMetadataServices.JsonArrayConverter : null;

    internal static JsonConverter? CreateJsonNodeConverter(Type typeToConvert, Type _, JsonSerializerOptions __) =>
        typeToConvert == typeof(JsonNode) ? JsonMetadataServices.JsonNodeConverter : null;

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateMemoryConverter(Type typeToConvert, Type _, JsonSerializerOptions __)
    {
        if (!typeToConvert.IsGenericType || typeToConvert.GetGenericTypeDefinition() != typeof(Memory<>))
        {
            return null;
        }

        Type elementType = typeToConvert.GetGenericArguments()[0];
        if (elementType == typeof(byte))
        {
            return JsonMetadataServices.MemoryByteConverter;
        }

        return (JsonConverter)Activator.CreateInstance(typeof(MemoryConverter<>).MakeGenericType(elementType))!;
    }

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateReadOnlyMemoryConverter(Type typeToConvert, Type _, JsonSerializerOptions __)
    {
        if (!typeToConvert.IsGenericType || typeToConvert.GetGenericTypeDefinition() != typeof(ReadOnlyMemory<>))
        {
            return null;
        }

        Type elementType = typeToConvert.GetGenericArguments()[0];
        if (elementType == typeof(byte))
        {
            return JsonMetadataServices.ReadOnlyMemoryByteConverter;
        }

        return (JsonConverter)Activator.CreateInstance(typeof(ReadOnlyMemoryConverter<>).MakeGenericType(elementType))!;
    }

    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateJsonUnionConverter(Type typeToConvert, Type _, JsonSerializerOptions __)
    {
        Type converterType = typeof(JsonUnionConverter<>).MakeGenericType(typeToConvert);
        return (JsonConverter)Activator.CreateInstance(converterType)!;
    }

    // --- F# Converter Helpers (each isolated so unused FSharp*Converter types trim away) ---

    [RequiresUnreferencedCode(FSharpCoreReflectionProxy.FSharpCoreUnreferencedCodeMessage)]
    [RequiresDynamicCode(FSharpCoreReflectionProxy.FSharpCoreUnreferencedCodeMessage)]
    internal static JsonConverter? CreateFSharpOptionConverter(Type typeToConvert, Type _, JsonSerializerOptions options)
    {
        FSharpCoreReflectionProxy.EnsureInitialized(typeToConvert.Assembly);
        Type elementType = typeToConvert.GetGenericArguments()[0];
        Type converterType = typeof(FSharpOptionConverter<,>).MakeGenericType(typeToConvert, elementType);
        return (JsonConverter)Activator.CreateInstance(converterType, [options.GetConverterInternal(elementType)])!;
    }

    [RequiresUnreferencedCode(FSharpCoreReflectionProxy.FSharpCoreUnreferencedCodeMessage)]
    [RequiresDynamicCode(FSharpCoreReflectionProxy.FSharpCoreUnreferencedCodeMessage)]
    internal static JsonConverter? CreateFSharpValueOptionConverter(Type typeToConvert, Type _, JsonSerializerOptions options)
    {
        FSharpCoreReflectionProxy.EnsureInitialized(typeToConvert.Assembly);
        Type elementType = typeToConvert.GetGenericArguments()[0];
        Type converterType = typeof(FSharpValueOptionConverter<,>).MakeGenericType(typeToConvert, elementType);
        return (JsonConverter)Activator.CreateInstance(converterType, [options.GetConverterInternal(elementType)])!;
    }

    [RequiresUnreferencedCode(FSharpCoreReflectionProxy.FSharpCoreUnreferencedCodeMessage)]
    [RequiresDynamicCode(FSharpCoreReflectionProxy.FSharpCoreUnreferencedCodeMessage)]
    internal static JsonConverter? CreateFSharpListConverter(Type typeToConvert, Type _, JsonSerializerOptions __)
    {
        FSharpCoreReflectionProxy.EnsureInitialized(typeToConvert.Assembly);
        Type elementType = typeToConvert.GetGenericArguments()[0];
        Type converterType = typeof(FSharpListConverter<,>).MakeGenericType(typeToConvert, elementType);
        return (JsonConverter)Activator.CreateInstance(converterType)!;
    }

    [RequiresUnreferencedCode(FSharpCoreReflectionProxy.FSharpCoreUnreferencedCodeMessage)]
    [RequiresDynamicCode(FSharpCoreReflectionProxy.FSharpCoreUnreferencedCodeMessage)]
    internal static JsonConverter? CreateFSharpSetConverter(Type typeToConvert, Type _, JsonSerializerOptions __)
    {
        FSharpCoreReflectionProxy.EnsureInitialized(typeToConvert.Assembly);
        Type elementType = typeToConvert.GetGenericArguments()[0];
        Type converterType = typeof(FSharpSetConverter<,>).MakeGenericType(typeToConvert, elementType);
        return (JsonConverter)Activator.CreateInstance(converterType)!;
    }

    [RequiresUnreferencedCode(FSharpCoreReflectionProxy.FSharpCoreUnreferencedCodeMessage)]
    [RequiresDynamicCode(FSharpCoreReflectionProxy.FSharpCoreUnreferencedCodeMessage)]
    internal static JsonConverter? CreateFSharpMapConverter(Type typeToConvert, Type _, JsonSerializerOptions __)
    {
        FSharpCoreReflectionProxy.EnsureInitialized(typeToConvert.Assembly);
        Type[] genericArgs = typeToConvert.GetGenericArguments();
        Type converterType = typeof(FSharpMapConverter<,,>).MakeGenericType(typeToConvert, genericArgs[0], genericArgs[1]);
        return (JsonConverter)Activator.CreateInstance(converterType)!;
    }

    [RequiresUnreferencedCode(FSharpCoreReflectionProxy.FSharpCoreUnreferencedCodeMessage)]
    [RequiresDynamicCode(FSharpCoreReflectionProxy.FSharpCoreUnreferencedCodeMessage)]
    internal static JsonConverter? CreateFSharpRecordOrUnionConverter(Type typeToConvert, Type compilationMappingAttributeType, JsonSerializerOptions options)
    {
        FSharpCoreReflectionProxy proxy = FSharpCoreReflectionProxy.EnsureInitialized(compilationMappingAttributeType.Assembly);
        switch (proxy.DetectFSharpKind(typeToConvert))
        {
            case FSharpCoreReflectionProxy.FSharpKind.Record:
                ObjectConverterFactory recordFactory = LazyInitializer.EnsureInitialized(
                    ref s_fsharpRecordConverterFactory,
                    static () => new ObjectConverterFactory(useDefaultConstructorInUnannotatedStructs: false))!;
                return recordFactory.CreateConverter(typeToConvert, options);

            case FSharpCoreReflectionProxy.FSharpKind.Union:
                FSharpCoreReflectionProxy.FSharpUnionCaseInfo[] caseInfos = proxy.GetUnionCaseInfos(typeToConvert);
                Func<object, int> tagReader = proxy.CreateUnionTagReader(typeToConvert);
                string typeDiscriminatorPropertyName = typeToConvert
                    .GetCustomAttribute<JsonPolymorphicAttribute>(inherit: false)?.TypeDiscriminatorPropertyName
                    ?? JsonSerializer.TypePropertyName;

                if (!typeDiscriminatorPropertyName.Equals(JsonSerializer.TypePropertyName, StringComparison.Ordinal))
                {
                    byte[] utf8EncodedName = Encoding.UTF8.GetBytes(typeDiscriminatorPropertyName);
                    if ((JsonSerializer.GetMetadataPropertyName(utf8EncodedName, resolver: null) & ~MetadataPropertyName.Type) != 0)
                    {
                        ThrowHelper.ThrowInvalidOperationException_InvalidCustomTypeDiscriminatorPropertyName();
                    }
                }

                Type converterType = typeof(FSharpUnionConverter<>).MakeGenericType(typeToConvert);
                return (JsonConverter)Activator.CreateInstance(converterType, [caseInfos, tagReader, options, typeDiscriminatorPropertyName])!;

            default:
                return null;
        }
    }

    // --- Collection Converter Helpers ---

    private static Type GetValidatedElementType(Type matchedType)
    {
        Type elementType = matchedType.GetGenericArguments()[0];
        JsonTypeInfo.ValidateType(elementType);
        return elementType;
    }

    private static (Type KeyType, Type ValueType) GetValidatedDictionaryTypes(Type matchedType)
    {
        Type[] genericArgs = matchedType.GetGenericArguments();
        JsonTypeInfo.ValidateType(genericArgs[0]);
        JsonTypeInfo.ValidateType(genericArgs[1]);
        return (genericArgs[0], genericArgs[1]);
    }

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateIAsyncEnumerableConverter(Type typeToConvert, Type matchedType, JsonSerializerOptions _) =>
        (JsonConverter)Activator.CreateInstance(typeof(IAsyncEnumerableOfTConverter<,>).MakeGenericType(typeToConvert, GetValidatedElementType(matchedType)))!;

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateListOfTConverter(Type typeToConvert, Type matchedType, JsonSerializerOptions _) =>
        (JsonConverter)Activator.CreateInstance(typeof(ListOfTConverter<,>).MakeGenericType(typeToConvert, GetValidatedElementType(matchedType)))!;

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateDictionaryOfTKeyTValueConverter(Type typeToConvert, Type matchedType, JsonSerializerOptions _)
    {
        (Type keyType, Type valueType) = GetValidatedDictionaryTypes(matchedType);
        return (JsonConverter)Activator.CreateInstance(typeof(DictionaryOfTKeyTValueConverter<,,>).MakeGenericType(typeToConvert, keyType, valueType))!;
    }

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateImmutableSortedDictionaryConverter(Type typeToConvert, Type matchedType, JsonSerializerOptions _)
    {
        if (!typeToConvert.IsGenericType || typeToConvert.GetGenericTypeDefinition() != typeof(ImmutableSortedDictionary<,>))
        {
            return null;
        }

        (Type keyType, Type valueType) = GetValidatedDictionaryTypes(matchedType);
        return (JsonConverter)Activator.CreateInstance(typeof(ImmutableSortedDictionaryOfTKeyTValueConverter<,,>).MakeGenericType(typeToConvert, keyType, valueType))!;
    }

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateImmutableDictionaryConverter(Type typeToConvert, Type matchedType, JsonSerializerOptions _)
    {
        if (!typeToConvert.IsGenericType ||
            (typeToConvert.GetGenericTypeDefinition() != typeof(ImmutableDictionary<,>) &&
             typeToConvert.GetGenericTypeDefinition() != typeof(IImmutableDictionary<,>)))
        {
            return null;
        }

        (Type keyType, Type valueType) = GetValidatedDictionaryTypes(matchedType);
        return (JsonConverter)Activator.CreateInstance(typeof(ImmutableDictionaryOfTKeyTValueConverter<,,>).MakeGenericType(typeToConvert, keyType, valueType))!;
    }

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateIDictionaryOfTKeyTValueConverter(Type typeToConvert, Type matchedType, JsonSerializerOptions _)
    {
        (Type keyType, Type valueType) = GetValidatedDictionaryTypes(matchedType);
        return (JsonConverter)Activator.CreateInstance(typeof(IDictionaryOfTKeyTValueConverter<,,>).MakeGenericType(typeToConvert, keyType, valueType))!;
    }

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateIReadOnlyDictionaryOfTKeyTValueConverter(Type typeToConvert, Type matchedType, JsonSerializerOptions _)
    {
        (Type keyType, Type valueType) = GetValidatedDictionaryTypes(matchedType);
        return (JsonConverter)Activator.CreateInstance(typeof(IReadOnlyDictionaryOfTKeyTValueConverter<,,>).MakeGenericType(typeToConvert, keyType, valueType))!;
    }

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateImmutableEnumerableConverter(Type typeToConvert, Type matchedType, JsonSerializerOptions _) =>
        (JsonConverter)Activator.CreateInstance(typeof(ImmutableEnumerableOfTConverter<,>).MakeGenericType(typeToConvert, GetValidatedElementType(matchedType)))!;

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateIListOfTConverter(Type typeToConvert, Type matchedType, JsonSerializerOptions _) =>
        (JsonConverter)Activator.CreateInstance(typeof(IListOfTConverter<,>).MakeGenericType(typeToConvert, GetValidatedElementType(matchedType)))!;

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateISetOfTConverter(Type typeToConvert, Type matchedType, JsonSerializerOptions _) =>
        (JsonConverter)Activator.CreateInstance(typeof(ISetOfTConverter<,>).MakeGenericType(typeToConvert, GetValidatedElementType(matchedType)))!;

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateIReadOnlySetOfTConverter(Type typeToConvert, Type matchedType, JsonSerializerOptions _) =>
        (JsonConverter)Activator.CreateInstance(typeof(IReadOnlySetOfTConverter<,>).MakeGenericType(typeToConvert, GetValidatedElementType(matchedType)))!;

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateICollectionOfTConverter(Type typeToConvert, Type matchedType, JsonSerializerOptions _) =>
        (JsonConverter)Activator.CreateInstance(typeof(ICollectionOfTConverter<,>).MakeGenericType(typeToConvert, GetValidatedElementType(matchedType)))!;

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateStackOfTConverter(Type typeToConvert, Type matchedType, JsonSerializerOptions _) =>
        (JsonConverter)Activator.CreateInstance(typeof(StackOfTConverter<,>).MakeGenericType(typeToConvert, GetValidatedElementType(matchedType)))!;

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateQueueOfTConverter(Type typeToConvert, Type matchedType, JsonSerializerOptions _) =>
        (JsonConverter)Activator.CreateInstance(typeof(QueueOfTConverter<,>).MakeGenericType(typeToConvert, GetValidatedElementType(matchedType)))!;

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateConcurrentStackOfTConverter(Type typeToConvert, Type matchedType, JsonSerializerOptions _) =>
        (JsonConverter)Activator.CreateInstance(typeof(ConcurrentStackOfTConverter<,>).MakeGenericType(typeToConvert, GetValidatedElementType(matchedType)))!;

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateConcurrentQueueOfTConverter(Type typeToConvert, Type matchedType, JsonSerializerOptions _) =>
        (JsonConverter)Activator.CreateInstance(typeof(ConcurrentQueueOfTConverter<,>).MakeGenericType(typeToConvert, GetValidatedElementType(matchedType)))!;

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateIEnumerableOfTConverter(Type typeToConvert, Type matchedType, JsonSerializerOptions _) =>
        (JsonConverter)Activator.CreateInstance(typeof(IEnumerableOfTConverter<,>).MakeGenericType(typeToConvert, GetValidatedElementType(matchedType)))!;

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateIDictionaryConverter(Type typeToConvert, Type _, JsonSerializerOptions __)
    {
        if (!typeof(IDictionary).IsAssignableFrom(typeToConvert))
        {
            return null;
        }

        if (typeToConvert == typeof(IDictionary))
        {
            return LazyInitializer.EnsureInitialized(ref s_converterForIDictionary, static () => new IDictionaryConverter<IDictionary>());
        }

        return (JsonConverter)Activator.CreateInstance(typeof(IDictionaryConverter<>).MakeGenericType(typeToConvert))!;
    }

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateIListConverter(Type typeToConvert, Type _, JsonSerializerOptions __)
    {
        if (!typeof(IList).IsAssignableFrom(typeToConvert))
        {
            return null;
        }

        if (typeToConvert == typeof(IList))
        {
            return LazyInitializer.EnsureInitialized(ref s_converterForIList, static () => new IListConverter<IList>());
        }

        return (JsonConverter)Activator.CreateInstance(typeof(IListConverter<>).MakeGenericType(typeToConvert))!;
    }

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateIEnumerableConverter(Type typeToConvert, Type _, JsonSerializerOptions __)
    {
        if (!typeof(IEnumerable).IsAssignableFrom(typeToConvert))
        {
            return null;
        }

        if (typeToConvert == typeof(IEnumerable))
        {
            return LazyInitializer.EnsureInitialized(ref s_converterForIEnumerable, static () => new IEnumerableConverter<IEnumerable>());
        }

        return (JsonConverter)Activator.CreateInstance(typeof(IEnumerableConverter<>).MakeGenericType(typeToConvert))!;
    }

    // --- Non-generic Stack & Queue Helpers (strongly typed; no Type.GetType or Push/Enqueue reflection) ---

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateStackConverter(Type typeToConvert, Type _, JsonSerializerOptions __)
    {
        if (!typeof(Stack).IsAssignableFrom(typeToConvert))
        {
            return null;
        }

        return typeToConvert == typeof(Stack)
            ? new StackOrQueueConverter<Stack>()
            : (JsonConverter)Activator.CreateInstance(typeof(StackOrQueueConverter<>).MakeGenericType(typeToConvert))!;
    }

    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static JsonConverter? CreateQueueConverter(Type typeToConvert, Type _, JsonSerializerOptions __)
    {
        if (!typeof(Queue).IsAssignableFrom(typeToConvert))
        {
            return null;
        }

        return typeToConvert == typeof(Queue)
            ? new StackOrQueueConverter<Queue>()
            : (JsonConverter)Activator.CreateInstance(typeof(StackOrQueueConverter<>).MakeGenericType(typeToConvert))!;
    }

    internal static void ConfigureStackDeserialization(JsonTypeInfo jsonTypeInfo, JsonSerializerOptions _)
    {
        if (jsonTypeInfo.Type == typeof(Stack))
        {
            jsonTypeInfo.SetCreateObjectForDeserializationIfUnset(static () => new Stack());
        }

        // Action<in T1, in T2> is contravariant in T1, so Action<Stack, object?> is also Action<TDerivedStack, object?>.
        jsonTypeInfo.AddMethodDelegate = new Action<Stack, object?>(static (stack, item) => stack.Push(item));
    }

    internal static void ConfigureQueueDeserialization(JsonTypeInfo jsonTypeInfo, JsonSerializerOptions _)
    {
        if (jsonTypeInfo.Type == typeof(Queue))
        {
            jsonTypeInfo.SetCreateObjectForDeserializationIfUnset(static () => new Queue());
        }

        // Action<in T1, in T2> is contravariant in T1, so Action<Queue, object?> is also Action<TDerivedQueue, object?>.
        jsonTypeInfo.AddMethodDelegate = new Action<Queue, object?>(static (queue, item) => queue.Enqueue(item));
    }

    // --- Immutable Collection Deserialization Configurators (binds directly to Immutable*.CreateRange without extra wrapper generic instantiations) ---

    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static void ConfigureImmutableArray(JsonTypeInfo ti, JsonSerializerOptions _) =>
        ti.Converter.ConfigureCreateRangeDelegate(ti, new Func<IEnumerable<object>, ImmutableArray<object>>(ImmutableArray.CreateRange).Method.GetGenericMethodDefinition());
    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static void ConfigureImmutableList(JsonTypeInfo ti, JsonSerializerOptions _) =>
        ti.Converter.ConfigureCreateRangeDelegate(ti, new Func<IEnumerable<object>, ImmutableList<object>>(ImmutableList.CreateRange).Method.GetGenericMethodDefinition());
    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static void ConfigureIImmutableList(JsonTypeInfo ti, JsonSerializerOptions _) => ConfigureImmutableList(ti, _);
    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static void ConfigureImmutableStack(JsonTypeInfo ti, JsonSerializerOptions _) =>
        ti.Converter.ConfigureCreateRangeDelegate(ti, new Func<IEnumerable<object>, ImmutableStack<object>>(ImmutableStack.CreateRange).Method.GetGenericMethodDefinition());
    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static void ConfigureIImmutableStack(JsonTypeInfo ti, JsonSerializerOptions _) => ConfigureImmutableStack(ti, _);
    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static void ConfigureImmutableQueue(JsonTypeInfo ti, JsonSerializerOptions _) =>
        ti.Converter.ConfigureCreateRangeDelegate(ti, new Func<IEnumerable<object>, ImmutableQueue<object>>(ImmutableQueue.CreateRange).Method.GetGenericMethodDefinition());
    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static void ConfigureIImmutableQueue(JsonTypeInfo ti, JsonSerializerOptions _) => ConfigureImmutableQueue(ti, _);
    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static void ConfigureImmutableSortedSet(JsonTypeInfo ti, JsonSerializerOptions _) =>
        ti.Converter.ConfigureCreateRangeDelegate(ti, new Func<IEnumerable<object>, ImmutableSortedSet<object>>(ImmutableSortedSet.CreateRange).Method.GetGenericMethodDefinition());
    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static void ConfigureImmutableHashSet(JsonTypeInfo ti, JsonSerializerOptions _) =>
        ti.Converter.ConfigureCreateRangeDelegate(ti, new Func<IEnumerable<object>, ImmutableHashSet<object>>(ImmutableHashSet.CreateRange).Method.GetGenericMethodDefinition());
    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static void ConfigureIImmutableSet(JsonTypeInfo ti, JsonSerializerOptions _) => ConfigureImmutableHashSet(ti, _);
    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static void ConfigureImmutableDictionary(JsonTypeInfo ti, JsonSerializerOptions _) =>
        ti.Converter.ConfigureCreateRangeDelegate(ti, new Func<IEnumerable<KeyValuePair<object, object?>>, ImmutableDictionary<object, object?>>(ImmutableDictionary.CreateRange).Method.GetGenericMethodDefinition());
    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static void ConfigureIImmutableDictionary(JsonTypeInfo ti, JsonSerializerOptions _) => ConfigureImmutableDictionary(ti, _);
    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal static void ConfigureImmutableSortedDictionary(JsonTypeInfo ti, JsonSerializerOptions _) =>
        ti.Converter.ConfigureCreateRangeDelegate(ti, new Func<IEnumerable<KeyValuePair<object, object?>>, ImmutableSortedDictionary<object, object?>>(ImmutableSortedDictionary.CreateRange).Method.GetGenericMethodDefinition());
}

// ===============================================================================================
// Serialization Type Map (ProxyTypeMap — conditioned on ConstructedTypeSymbol / MetadataTypeSymbol)
// Also handles all value types on deserialization since JsonTypeInfo<TStruct> / UnboxOnRead<TStruct>
// and reflectable struct properties always mark ConstructedTypeSymbol(TStruct), avoiding false
// rooting from ldtoken typeof(Int128)/typeof(UInt128) in CoreLib generic math conversions.
// ===============================================================================================
[UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026:RequiresUnreferencedCode",
    Justification = "TypeMap entries are only accessed when DefaultJsonTypeInfoResolver (marked RequiresUnreferencedCode) is active.")]
[UnconditionalSuppressMessage("AotAnalysis", "IL3050:RequiresDynamicCode",
    Justification = "TypeMap entries are only accessed when DefaultJsonTypeInfoResolver (marked RequiresDynamicCode) is active.")]
internal sealed class JsonSerializationTypeMap : JsonConverterTypeMapHelpers
{
    // Simple converters (35)
    [TypeMapAssociation(typeof(bool))]
    private static JsonSerializationProvider Boolean() => new(&CreateBooleanConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(byte))]
    private static JsonSerializationProvider Byte() => new(&CreateByteConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(byte[]))]
    private static JsonSerializationProvider ByteArray() => new(&CreateByteArrayConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(char))]
    private static JsonSerializationProvider Char() => new(&CreateCharConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(DateTime))]
    private static JsonSerializationProvider DateTime() => new(&CreateDateTimeConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(DateTimeOffset))]
    private static JsonSerializationProvider DateTimeOffset() => new(&CreateDateTimeOffsetConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(DateOnly))]
    private static JsonSerializationProvider DateOnly() => new(&CreateDateOnlyConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(TimeOnly))]
    private static JsonSerializationProvider TimeOnly() => new(&CreateTimeOnlyConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(Half))]
    private static JsonSerializationProvider Half() => new(&CreateHalfConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(double))]
    private static JsonSerializationProvider Double() => new(&CreateDoubleConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(decimal))]
    private static JsonSerializationProvider Decimal() => new(&CreateDecimalConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(Guid))]
    private static JsonSerializationProvider Guid() => new(&CreateGuidConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(short))]
    private static JsonSerializationProvider Int16() => new(&CreateInt16Converter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(int))]
    private static JsonSerializationProvider Int32() => new(&CreateInt32Converter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(long))]
    private static JsonSerializationProvider Int64() => new(&CreateInt64Converter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(JsonElement))]
    private static JsonSerializationProvider JsonElement() => new(&CreateJsonElementConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(JsonDocument))]
    private static JsonSerializationProvider JsonDocument() => new(&CreateJsonDocumentConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(Memory<byte>))]
    private static JsonSerializationProvider MemoryByte() => new(&CreateMemoryByteConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(ReadOnlyMemory<byte>))]
    private static JsonSerializationProvider ReadOnlyMemoryByte() => new(&CreateReadOnlyMemoryByteConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(object))]
    private static JsonSerializationProvider Object() => new(&CreateObjectSimpleConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(sbyte))]
    private static JsonSerializationProvider SByte() => new(&CreateSByteConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(float))]
    private static JsonSerializationProvider Single() => new(&CreateSingleConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(string))]
    private static JsonSerializationProvider String() => new(&CreateStringConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(TimeSpan))]
    private static JsonSerializationProvider TimeSpan() => new(&CreateTimeSpanConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(ushort))]
    private static JsonSerializationProvider UInt16() => new(&CreateUInt16Converter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(uint))]
    private static JsonSerializationProvider UInt32() => new(&CreateUInt32Converter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(ulong))]
    private static JsonSerializationProvider UInt64() => new(&CreateUInt64Converter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(Int128))]
    private static JsonSerializationProvider Int128() => new(&CreateInt128Converter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(UInt128))]
    private static JsonSerializationProvider UInt128() => new(&CreateUInt128Converter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(BFloat16))]
    private static JsonSerializationProvider BFloat16() => new(&CreateBFloat16Converter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(Decimal32))]
    private static JsonSerializationProvider Decimal32() => new(&CreateDecimal32Converter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(Decimal64))]
    private static JsonSerializationProvider Decimal64() => new(&CreateDecimal64Converter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(Decimal128))]
    private static JsonSerializationProvider Decimal128() => new(&CreateDecimal128Converter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(Uri))]
    private static JsonSerializationProvider Uri() => new(&CreateUriConverter, isSimpleConverter: true);
    [TypeMapAssociation(typeof(Version))]
    private static JsonSerializationProvider Version() => new(&CreateVersionConverter, isSimpleConverter: true);

    // Unsupported types
    [TypeMapAssociation(typeof(MemberInfo))]
    private static JsonSerializationProvider MemberInfo() => new(&CreateUnsupportedConverter, ConverterPriority.Unsupported, ConverterMatchFlags.ExactOrBase);
    [TypeMapAssociation(typeof(SerializationInfo))]
    private static JsonSerializationProvider SerializationInfo() => new(&CreateUnsupportedConverter, ConverterPriority.Unsupported);
    [TypeMapAssociation(typeof(IntPtr))]
    private static JsonSerializationProvider IntPtr() => new(&CreateUnsupportedConverter, ConverterPriority.Unsupported);
    [TypeMapAssociation(typeof(UIntPtr))]
    private static JsonSerializationProvider UIntPtr() => new(&CreateUnsupportedConverter, ConverterPriority.Unsupported);
    [TypeMapAssociation(typeof(Delegate))]
    private static JsonSerializationProvider Delegate() => new(&CreateUnsupportedConverter, ConverterPriority.Unsupported, ConverterMatchFlags.ExactOrBase);

    // Nullable<T>
    [TypeMapAssociation(typeof(Nullable<>))]
    private static JsonSerializationProvider NullableOfT() => new(&CreateNullableConverter, ConverterPriority.Nullable);

    // JsonNode hierarchy
    [TypeMapAssociation(typeof(JsonValue))]
    private static JsonSerializationProvider JsonValue() => new(&CreateJsonValueConverter, ConverterPriority.JsonNode, ConverterMatchFlags.ExactOrBase);
    [TypeMapAssociation(typeof(JsonObject))]
    private static JsonSerializationProvider JsonObject() => new(&CreateJsonObjectConverter, ConverterPriority.JsonNode);
    [TypeMapAssociation(typeof(JsonArray))]
    private static JsonSerializationProvider JsonArray() => new(&CreateJsonArrayConverter, ConverterPriority.JsonNode);
    [TypeMapAssociation(typeof(JsonNode))]
    private static JsonSerializationProvider JsonNode() => new(&CreateJsonNodeConverter, ConverterPriority.JsonNode);

    // F# types (optional FSharp.Core stub; skipped when FSharp.Core is absent)
    [TypeMapAssociation(typeof(Microsoft.FSharp.Core.FSharpOption<>))]
    private static JsonSerializationProvider FSharpOption() => new(&CreateFSharpOptionConverter, ConverterPriority.FSharp);
    [TypeMapAssociation(typeof(Microsoft.FSharp.Core.FSharpValueOption<>))]
    private static JsonSerializationProvider FSharpValueOption() => new(&CreateFSharpValueOptionConverter, ConverterPriority.FSharp);
    [TypeMapAssociation(typeof(Microsoft.FSharp.Collections.FSharpList<>))]
    private static JsonSerializationProvider FSharpList() => new(&CreateFSharpListConverter, ConverterPriority.FSharp);
    [TypeMapAssociation(typeof(Microsoft.FSharp.Collections.FSharpSet<>))]
    private static JsonSerializationProvider FSharpSet() => new(&CreateFSharpSetConverter, ConverterPriority.FSharp);
    [TypeMapAssociation(typeof(Microsoft.FSharp.Collections.FSharpMap<,>))]
    private static JsonSerializationProvider FSharpMap() => new(&CreateFSharpMapConverter, ConverterPriority.FSharp);
    [TypeMapAssociation(typeof(Microsoft.FSharp.Core.CompilationMappingAttribute))]
    private static JsonSerializationProvider FSharpCompilationMapping() => new(&CreateFSharpRecordOrUnionConverter, ConverterPriority.FSharp, ConverterMatchFlags.Attribute);

    // Memory<T> and ReadOnlyMemory<T>
    [TypeMapAssociation(typeof(Memory<>))]
    private static JsonSerializationProvider MemoryOfT() => new(&CreateMemoryConverter, ConverterPriority.Memory);
    [TypeMapAssociation(typeof(ReadOnlyMemory<>))]
    private static JsonSerializationProvider ReadOnlyMemoryOfT() => new(&CreateReadOnlyMemoryConverter, ConverterPriority.Memory);

    // Collections
    [TypeMapAssociation(typeof(IAsyncEnumerable<>))]
    private static JsonSerializationProvider IAsyncEnumerableOfT() => new(&CreateIAsyncEnumerableConverter, ConverterPriority.IAsyncEnumerable, ConverterMatchFlags.ExactOrInterface);
    [TypeMapAssociation(typeof(List<>))]
    private static JsonSerializationProvider ListOfT() => new(&CreateListOfTConverter, ConverterPriority.ListOfT, ConverterMatchFlags.ExactOrBase);
    [TypeMapAssociation(typeof(Dictionary<,>))]
    private static JsonSerializationProvider DictionaryOfTKeyTValue() => new(&CreateDictionaryOfTKeyTValueConverter, ConverterPriority.DictionaryOfTKeyTValue, ConverterMatchFlags.ExactOrBase);

    [TypeMapAssociation(typeof(ImmutableSortedDictionary<,>))]
    private static JsonSerializationProvider ImmutableSortedDictionaryOfTKeyTValue() => new(&CreateImmutableSortedDictionaryConverter, ConverterPriority.ImmutableDictionary);
    [TypeMapAssociation(typeof(ImmutableDictionary<,>))]
    [TypeMapAssociation(typeof(IImmutableDictionary<,>))]
    private static JsonSerializationProvider ImmutableDictionaryOfTKeyTValue() => new(&CreateImmutableDictionaryConverter, ConverterPriority.ImmutableDictionary);

    [TypeMapAssociation(typeof(IDictionary<,>))]
    private static JsonSerializationProvider IDictionaryOfTKeyTValue() => new(&CreateIDictionaryOfTKeyTValueConverter, ConverterPriority.IDictionaryOfTKeyTValue, ConverterMatchFlags.ExactOrInterface);
    [TypeMapAssociation(typeof(IReadOnlyDictionary<,>))]
    private static JsonSerializationProvider IReadOnlyDictionaryOfTKeyTValue() => new(&CreateIReadOnlyDictionaryOfTKeyTValueConverter, ConverterPriority.IReadOnlyDictionaryOfTKeyTValue, ConverterMatchFlags.ExactOrInterface);

    [TypeMapAssociation(typeof(ImmutableArray<>))]
    [TypeMapAssociation(typeof(ImmutableList<>))]
    [TypeMapAssociation(typeof(IImmutableList<>))]
    [TypeMapAssociation(typeof(ImmutableStack<>))]
    [TypeMapAssociation(typeof(IImmutableStack<>))]
    [TypeMapAssociation(typeof(ImmutableQueue<>))]
    [TypeMapAssociation(typeof(IImmutableQueue<>))]
    [TypeMapAssociation(typeof(ImmutableSortedSet<>))]
        [TypeMapAssociation(typeof(ImmutableHashSet<>))]
        [TypeMapAssociation(typeof(IImmutableSet<>))]
        private static JsonSerializationProvider ImmutableEnumerableOfT() => new(&CreateImmutableEnumerableConverter, ConverterPriority.ImmutableEnumerable);

        [TypeMapAssociation(typeof(IList<>))]
        private static JsonSerializationProvider IListOfT() => new(&CreateIListOfTConverter, ConverterPriority.IListOfT, ConverterMatchFlags.ExactOrInterface);
        [TypeMapAssociation(typeof(ISet<>))]
        private static JsonSerializationProvider ISetOfT() => new(&CreateISetOfTConverter, ConverterPriority.ISetOfT, ConverterMatchFlags.ExactOrInterface);
        [TypeMapAssociation(typeof(IReadOnlySet<>))]
        private static JsonSerializationProvider IReadOnlySetOfT() => new(&CreateIReadOnlySetOfTConverter, ConverterPriority.IReadOnlySetOfT, ConverterMatchFlags.ExactOrInterface);
        [TypeMapAssociation(typeof(ICollection<>))]
        private static JsonSerializationProvider ICollectionOfT() => new(&CreateICollectionOfTConverter, ConverterPriority.ICollectionOfT, ConverterMatchFlags.ExactOrInterface);
        [TypeMapAssociation(typeof(Stack<>))]
        private static JsonSerializationProvider StackOfT() => new(&CreateStackOfTConverter, ConverterPriority.StackOfT, ConverterMatchFlags.ExactOrBase);
        [TypeMapAssociation(typeof(Queue<>))]
        private static JsonSerializationProvider QueueOfT() => new(&CreateQueueOfTConverter, ConverterPriority.QueueOfT, ConverterMatchFlags.ExactOrBase);
        [TypeMapAssociation(typeof(ConcurrentStack<>))]
        private static JsonSerializationProvider ConcurrentStackOfT() => new(&CreateConcurrentStackOfTConverter, ConverterPriority.ConcurrentStackOfT, ConverterMatchFlags.ExactOrBase);
        [TypeMapAssociation(typeof(ConcurrentQueue<>))]
        private static JsonSerializationProvider ConcurrentQueueOfT() => new(&CreateConcurrentQueueOfTConverter, ConverterPriority.ConcurrentQueueOfT, ConverterMatchFlags.ExactOrBase);
        [TypeMapAssociation(typeof(IEnumerable<>))]
        private static JsonSerializationProvider IEnumerableOfT() => new(&CreateIEnumerableOfTConverter, ConverterPriority.IEnumerableOfT, ConverterMatchFlags.ExactOrInterface);

        [TypeMapAssociation(typeof(IDictionary))]
        private static JsonSerializationProvider IDictionary() => new(&CreateIDictionaryConverter, ConverterPriority.IDictionary, ConverterMatchFlags.ExactOrInterface);
        [TypeMapAssociation(typeof(IList))]
        private static JsonSerializationProvider IList() => new(&CreateIListConverter, ConverterPriority.IList, ConverterMatchFlags.ExactOrInterface);
        [TypeMapAssociation(typeof(Stack))]
        private static JsonSerializationProvider Stack() => new(&CreateStackConverter, ConverterPriority.StackOrQueue, ConverterMatchFlags.ExactOrBase);
        [TypeMapAssociation(typeof(Queue))]
        private static JsonSerializationProvider Queue() => new(&CreateQueueConverter, ConverterPriority.StackOrQueue, ConverterMatchFlags.ExactOrBase);
        [TypeMapAssociation(typeof(IEnumerable))]
        private static JsonSerializationProvider IEnumerable() => new(&CreateIEnumerableConverter, ConverterPriority.IEnumerable, ConverterMatchFlags.ExactOrInterface);

    // Union
    [TypeMapAssociation(typeof(UnionAttribute))]
    private static JsonSerializationProvider Union() => new(&CreateJsonUnionConverter, ConverterPriority.Union, ConverterMatchFlags.Attribute);
}

// ================================================================================
// Deserialization Type Map (ExternalTypeMap — conditioned on trimTarget reference)
// ================================================================================
#pragma warning disable CS3016 // Arrays as attribute arguments is not CLS-compliant
[UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026:RequiresUnreferencedCode",
    Justification = "TypeMap entries are only accessed when reflection deserialization (marked RequiresUnreferencedCode) is enabled.")]
[UnconditionalSuppressMessage("AotAnalysis", "IL3050:RequiresDynamicCode",
    Justification = "TypeMap entries are only accessed when reflection deserialization (marked RequiresDynamicCode) is enabled.")]
internal sealed class JsonDeserializationTypeMap : JsonConverterTypeMapHelpers
{
    // Reference-type simple converters (value types resolve via JsonSerializationTypeMap fallback)
    [TypeMap("System.Byte[]", typeof(byte[]))]
    private static JsonDeserializationProvider ByteArray() => new(&CreateByteArrayConverter, isSimpleConverter: true);
    [TypeMap("System.Text.Json.JsonDocument", typeof(JsonDocument))]
    private static JsonDeserializationProvider JsonDocument() => new(&CreateJsonDocumentConverter, isSimpleConverter: true);
    [TypeMap("System.Object", typeof(object))]
    private static JsonDeserializationProvider Object() => new(&CreateObjectSimpleConverter, isSimpleConverter: true);
    [TypeMap("System.String", typeof(string))]
    private static JsonDeserializationProvider String() => new(&CreateStringConverter, isSimpleConverter: true);
    [TypeMap("System.Uri", typeof(Uri))]
    private static JsonDeserializationProvider Uri() => new(&CreateUriConverter, isSimpleConverter: true);
    [TypeMap("System.Version", typeof(Version))]
    private static JsonDeserializationProvider Version() => new(&CreateVersionConverter, isSimpleConverter: true);

    // Reference-type unsupported types
    [TypeMap("System.Reflection.MemberInfo", typeof(MemberInfo))]
    private static JsonDeserializationProvider MemberInfo() => new(&CreateUnsupportedConverter, ConverterPriority.Unsupported, ConverterMatchFlags.ExactOrBase);
    [TypeMap("System.Runtime.Serialization.SerializationInfo", typeof(SerializationInfo))]
    private static JsonDeserializationProvider SerializationInfo() => new(&CreateUnsupportedConverter, ConverterPriority.Unsupported);
    [TypeMap("System.Delegate", typeof(Delegate))]
    private static JsonDeserializationProvider Delegate() => new(&CreateUnsupportedConverter, ConverterPriority.Unsupported, ConverterMatchFlags.ExactOrBase);

    // JsonNode hierarchy
    [TypeMap("System.Text.Json.Nodes.JsonValue", typeof(JsonValue))]
    private static JsonDeserializationProvider JsonValue() => new(&CreateJsonValueConverter, ConverterPriority.JsonNode, ConverterMatchFlags.ExactOrBase);
    [TypeMap("System.Text.Json.Nodes.JsonObject", typeof(JsonObject))]
    private static JsonDeserializationProvider JsonObject() => new(&CreateJsonObjectConverter, ConverterPriority.JsonNode);
    [TypeMap("System.Text.Json.Nodes.JsonArray", typeof(JsonArray))]
    private static JsonDeserializationProvider JsonArray() => new(&CreateJsonArrayConverter, ConverterPriority.JsonNode);
    [TypeMap("System.Text.Json.Nodes.JsonNode", typeof(JsonNode))]
    private static JsonDeserializationProvider JsonNode() => new(&CreateJsonNodeConverter, ConverterPriority.JsonNode);

    // F# reference types and attribute
    [TypeMap("Microsoft.FSharp.Core.FSharpOption`1", typeof(Microsoft.FSharp.Core.FSharpOption<>))]
    private static JsonDeserializationProvider FSharpOption() => new(&CreateFSharpOptionConverter, ConverterPriority.FSharp);
    [TypeMap("Microsoft.FSharp.Collections.FSharpList`1", typeof(Microsoft.FSharp.Collections.FSharpList<>))]
    private static JsonDeserializationProvider FSharpList() => new(&CreateFSharpListConverter, ConverterPriority.FSharp);
    [TypeMap("Microsoft.FSharp.Collections.FSharpSet`1", typeof(Microsoft.FSharp.Collections.FSharpSet<>))]
    private static JsonDeserializationProvider FSharpSet() => new(&CreateFSharpSetConverter, ConverterPriority.FSharp);
    [TypeMap("Microsoft.FSharp.Collections.FSharpMap`2", typeof(Microsoft.FSharp.Collections.FSharpMap<,>))]
    private static JsonDeserializationProvider FSharpMap() => new(&CreateFSharpMapConverter, ConverterPriority.FSharp);
    [TypeMap("Microsoft.FSharp.Core.CompilationMappingAttribute", typeof(Microsoft.FSharp.Core.CompilationMappingAttribute))]
    private static JsonDeserializationProvider FSharpCompilationMapping() => new(&CreateFSharpRecordOrUnionConverter, ConverterPriority.FSharp, ConverterMatchFlags.Attribute);

    // Collections (plus ImmutableArray<> for ConfigureImmutableArray deserialization hook)
    [TypeMap("System.Collections.Generic.IAsyncEnumerable`1", typeof(IAsyncEnumerable<>))]
        private static JsonDeserializationProvider IAsyncEnumerableOfT() => new(&CreateIAsyncEnumerableConverter, ConverterPriority.IAsyncEnumerable, ConverterMatchFlags.ExactOrInterface);
        [TypeMap("System.Collections.Generic.List`1", typeof(List<>))]
        private static JsonDeserializationProvider ListOfT() => new(&CreateListOfTConverter, ConverterPriority.ListOfT, ConverterMatchFlags.ExactOrBase);
        [TypeMap("System.Collections.Generic.Dictionary`2", typeof(Dictionary<,>))]
        private static JsonDeserializationProvider DictionaryOfTKeyTValue() => new(&CreateDictionaryOfTKeyTValueConverter, ConverterPriority.DictionaryOfTKeyTValue, ConverterMatchFlags.ExactOrBase);

        [TypeMap("System.Collections.Immutable.ImmutableSortedDictionary`2", typeof(ImmutableSortedDictionary<,>))]
        private static JsonDeserializationProvider ImmutableSortedDictionaryOfTKeyTValue() =>
            new(&CreateImmutableSortedDictionaryConverter, ConverterPriority.ImmutableDictionary, configureDeserialization: &ConfigureImmutableSortedDictionary);
        [TypeMap("System.Collections.Immutable.ImmutableDictionary`2", typeof(ImmutableDictionary<,>))]
        private static JsonDeserializationProvider ImmutableDictionaryOfTKeyTValue() =>
            new(&CreateImmutableDictionaryConverter, ConverterPriority.ImmutableDictionary, configureDeserialization: &ConfigureImmutableDictionary);
        [TypeMap("System.Collections.Immutable.IImmutableDictionary`2", typeof(IImmutableDictionary<,>))]
        private static JsonDeserializationProvider IImmutableDictionaryOfTKeyTValue() =>
            new(&CreateImmutableDictionaryConverter, ConverterPriority.ImmutableDictionary, configureDeserialization: &ConfigureIImmutableDictionary);

        [TypeMap("System.Collections.Generic.IDictionary`2", typeof(IDictionary<,>))]
        private static JsonDeserializationProvider IDictionaryOfTKeyTValue() => new(&CreateIDictionaryOfTKeyTValueConverter, ConverterPriority.IDictionaryOfTKeyTValue, ConverterMatchFlags.ExactOrInterface);
        [TypeMap("System.Collections.Generic.IReadOnlyDictionary`2", typeof(IReadOnlyDictionary<,>))]
        private static JsonDeserializationProvider IReadOnlyDictionaryOfTKeyTValue() => new(&CreateIReadOnlyDictionaryOfTKeyTValueConverter, ConverterPriority.IReadOnlyDictionaryOfTKeyTValue, ConverterMatchFlags.ExactOrInterface);

        [TypeMap("System.Collections.Immutable.ImmutableArray`1", typeof(ImmutableArray<>))]
        private static JsonDeserializationProvider ImmutableArrayOfT() =>
            new(&CreateImmutableEnumerableConverter, ConverterPriority.ImmutableEnumerable, configureDeserialization: &ConfigureImmutableArray);
        [TypeMap("System.Collections.Immutable.ImmutableList`1", typeof(ImmutableList<>))]
        private static JsonDeserializationProvider ImmutableListOfT() =>
            new(&CreateImmutableEnumerableConverter, ConverterPriority.ImmutableEnumerable, configureDeserialization: &ConfigureImmutableList);
        [TypeMap("System.Collections.Immutable.IImmutableList`1", typeof(IImmutableList<>))]
        private static JsonDeserializationProvider IImmutableListOfT() =>
            new(&CreateImmutableEnumerableConverter, ConverterPriority.ImmutableEnumerable, configureDeserialization: &ConfigureIImmutableList);
        [TypeMap("System.Collections.Immutable.ImmutableStack`1", typeof(ImmutableStack<>))]
        private static JsonDeserializationProvider ImmutableStackOfT() =>
            new(&CreateImmutableEnumerableConverter, ConverterPriority.ImmutableEnumerable, configureDeserialization: &ConfigureImmutableStack);
        [TypeMap("System.Collections.Immutable.IImmutableStack`1", typeof(IImmutableStack<>))]
        private static JsonDeserializationProvider IImmutableStackOfT() =>
            new(&CreateImmutableEnumerableConverter, ConverterPriority.ImmutableEnumerable, configureDeserialization: &ConfigureIImmutableStack);
        [TypeMap("System.Collections.Immutable.ImmutableQueue`1", typeof(ImmutableQueue<>))]
        private static JsonDeserializationProvider ImmutableQueueOfT() =>
            new(&CreateImmutableEnumerableConverter, ConverterPriority.ImmutableEnumerable, configureDeserialization: &ConfigureImmutableQueue);
        [TypeMap("System.Collections.Immutable.IImmutableQueue`1", typeof(IImmutableQueue<>))]
        private static JsonDeserializationProvider IImmutableQueueOfT() =>
            new(&CreateImmutableEnumerableConverter, ConverterPriority.ImmutableEnumerable, configureDeserialization: &ConfigureIImmutableQueue);
        [TypeMap("System.Collections.Immutable.ImmutableSortedSet`1", typeof(ImmutableSortedSet<>))]
        private static JsonDeserializationProvider ImmutableSortedSetOfT() =>
            new(&CreateImmutableEnumerableConverter, ConverterPriority.ImmutableEnumerable, configureDeserialization: &ConfigureImmutableSortedSet);
        [TypeMap("System.Collections.Immutable.ImmutableHashSet`1", typeof(ImmutableHashSet<>))]
        private static JsonDeserializationProvider ImmutableHashSetOfT() =>
            new(&CreateImmutableEnumerableConverter, ConverterPriority.ImmutableEnumerable, configureDeserialization: &ConfigureImmutableHashSet);
        [TypeMap("System.Collections.Immutable.IImmutableSet`1", typeof(IImmutableSet<>))]
        private static JsonDeserializationProvider IImmutableSetOfT() =>
            new(&CreateImmutableEnumerableConverter, ConverterPriority.ImmutableEnumerable, configureDeserialization: &ConfigureIImmutableSet);

        [TypeMap("System.Collections.Generic.IList`1", typeof(IList<>))]
        private static JsonDeserializationProvider IListOfT() => new(&CreateIListOfTConverter, ConverterPriority.IListOfT, ConverterMatchFlags.ExactOrInterface);
        [TypeMap("System.Collections.Generic.ISet`1", typeof(ISet<>))]
        private static JsonDeserializationProvider ISetOfT() => new(&CreateISetOfTConverter, ConverterPriority.ISetOfT, ConverterMatchFlags.ExactOrInterface);
        [TypeMap("System.Collections.Generic.IReadOnlySet`1", typeof(IReadOnlySet<>))]
        private static JsonDeserializationProvider IReadOnlySetOfT() => new(&CreateIReadOnlySetOfTConverter, ConverterPriority.IReadOnlySetOfT, ConverterMatchFlags.ExactOrInterface);
        [TypeMap("System.Collections.Generic.ICollection`1", typeof(ICollection<>))]
        private static JsonDeserializationProvider ICollectionOfT() => new(&CreateICollectionOfTConverter, ConverterPriority.ICollectionOfT, ConverterMatchFlags.ExactOrInterface);
        [TypeMap("System.Collections.Generic.Stack`1", typeof(Stack<>))]
        private static JsonDeserializationProvider StackOfT() => new(&CreateStackOfTConverter, ConverterPriority.StackOfT, ConverterMatchFlags.ExactOrBase);
        [TypeMap("System.Collections.Generic.Queue`1", typeof(Queue<>))]
        private static JsonDeserializationProvider QueueOfT() => new(&CreateQueueOfTConverter, ConverterPriority.QueueOfT, ConverterMatchFlags.ExactOrBase);
        [TypeMap("System.Collections.Concurrent.ConcurrentStack`1", typeof(ConcurrentStack<>))]
        private static JsonDeserializationProvider ConcurrentStackOfT() => new(&CreateConcurrentStackOfTConverter, ConverterPriority.ConcurrentStackOfT, ConverterMatchFlags.ExactOrBase);
        [TypeMap("System.Collections.Concurrent.ConcurrentQueue`1", typeof(ConcurrentQueue<>))]
        private static JsonDeserializationProvider ConcurrentQueueOfT() => new(&CreateConcurrentQueueOfTConverter, ConverterPriority.ConcurrentQueueOfT, ConverterMatchFlags.ExactOrBase);
        [TypeMap("System.Collections.Generic.IEnumerable`1", typeof(IEnumerable<>))]
        private static JsonDeserializationProvider IEnumerableOfT() => new(&CreateIEnumerableOfTConverter, ConverterPriority.IEnumerableOfT, ConverterMatchFlags.ExactOrInterface);

        [TypeMap("System.Collections.IDictionary", typeof(IDictionary))]
        private static JsonDeserializationProvider IDictionary() => new(&CreateIDictionaryConverter, ConverterPriority.IDictionary, ConverterMatchFlags.ExactOrInterface);
        [TypeMap("System.Collections.IList", typeof(IList))]
        private static JsonDeserializationProvider IList() => new(&CreateIListConverter, ConverterPriority.IList, ConverterMatchFlags.ExactOrInterface);
        [TypeMap("System.Collections.Stack", typeof(Stack))]
        private static JsonDeserializationProvider Stack() =>
            new(&CreateStackConverter, ConverterPriority.StackOrQueue, ConverterMatchFlags.ExactOrBase, configureDeserialization: &ConfigureStackDeserialization);
        [TypeMap("System.Collections.Queue", typeof(Queue))]
        private static JsonDeserializationProvider Queue() =>
            new(&CreateQueueConverter, ConverterPriority.StackOrQueue, ConverterMatchFlags.ExactOrBase, configureDeserialization: &ConfigureQueueDeserialization);
        [TypeMap("System.Collections.IEnumerable", typeof(IEnumerable))]
        private static JsonDeserializationProvider IEnumerable() => new(&CreateIEnumerableConverter, ConverterPriority.IEnumerable, ConverterMatchFlags.ExactOrInterface);

        // Union (unconditional key so downlevel polyfilled UnionAttribute in netstandard2.0 assemblies also matches)
        [TypeMap("System.Runtime.CompilerServices.UnionAttribute", typeof(UnionAttribute))]
        private static JsonDeserializationProvider Union() => new(&CreateJsonUnionConverter, ConverterPriority.Union, ConverterMatchFlags.Attribute);
    }
#pragma warning restore CS3016

// Uses a function pointer so the [TypeMapAssociation] entry preinitializes into read-only data under NativeAOT.
internal readonly struct DeserializationHook
{
    public readonly delegate*<JsonTypeInfo, void> Invoke;

    public DeserializationHook(delegate*<JsonTypeInfo, void> invoke) => Invoke = invoke;
}

[UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026:RequiresUnreferencedCode",
    Justification = "Only invoked when DefaultJsonTypeInfoResolver (marked RequiresUnreferencedCode) was instantiated.")]
[UnconditionalSuppressMessage("AotAnalysis", "IL3050:RequiresDynamicCode",
    Justification = "Only invoked when DefaultJsonTypeInfoResolver (marked RequiresDynamicCode) was instantiated.")]
internal sealed class ReflectionDeserializationHookMap
{
    [TypeMapAssociation(typeof(DefaultJsonTypeInfoResolver))]
    private static DeserializationHook GetDefaultResolverDeserializationHook() =>
        new(&DefaultJsonTypeInfoResolver.EnsureDeserializationConfigured);
}
