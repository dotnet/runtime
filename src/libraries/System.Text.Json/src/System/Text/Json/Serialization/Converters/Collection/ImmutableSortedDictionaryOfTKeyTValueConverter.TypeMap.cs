// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json.Serialization.Metadata;

namespace System.Text.Json.Serialization.Converters;

internal sealed partial class ImmutableSortedDictionaryOfTKeyTValueConverter<TDictionary, TKey, TValue>
{
    static partial void EnsureDeserializationConfigured(JsonTypeInfo typeInfo)
    {
        if (typeInfo.CreateObjectWithArgs is null)
        {
            typeInfo.EnsureDeserializationConfiguredForRead();
        }
    }

    [RequiresUnreferencedCode(JsonSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(JsonSerializer.SerializationRequiresDynamicCodeMessage)]
    internal override void ConfigureCreateRangeDelegate(JsonTypeInfo jsonTypeInfo, MethodInfo openCreateRangeMethod)
    {
        jsonTypeInfo.CreateObjectWithArgs = openCreateRangeMethod
            .MakeGenericMethod(typeof(TKey), typeof(TValue))
            .CreateDelegate<Func<IEnumerable<KeyValuePair<TKey, TValue>>, TDictionary>>();
    }
}
