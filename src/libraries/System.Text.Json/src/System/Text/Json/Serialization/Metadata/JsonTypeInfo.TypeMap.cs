// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace System.Text.Json.Serialization.Metadata;

public abstract partial class JsonTypeInfo
{
    internal volatile bool _isDeserializationConfigured;

    internal void SetCreateObjectForDeserializationIfUnset(Func<object> createObject)
    {
        if (!IsReadOnly || !IsCustomized)
        {
            _createObject ??= createObject;
            CreateObjectForExtensionDataProperty ??= createObject;
        }
    }

    internal void EnsureDeserializationConfiguredForRead()
    {
        if (_isDeserializationConfigured || OriginatingResolver is null)
        {
            return;
        }

        IReadOnlyDictionary<Type, DeserializationHook> hookMap = GetDeserializationHookMap();
        for (Type? resolverType = OriginatingResolver.GetType();
            resolverType is not null && resolverType != typeof(object);
            resolverType = resolverType.BaseType)
        {
            if (hookMap.TryGetValue(resolverType, out DeserializationHook hook) && hook.Invoke != null)
            {
                unsafe
                {
                    hook.Invoke(this);
                }
                return;
            }
        }

        _isDeserializationConfigured = true;

        [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026:RequiresUnreferencedCode",
            Justification = "TypeMapping.GetOrCreateProxyTypeMapping is handled by the trimmer and AOT compiler as an intrinsic.")]
        static IReadOnlyDictionary<Type, DeserializationHook> GetDeserializationHookMap() =>
            TypeMapping.GetOrCreateProxyTypeMapping<ReflectionDeserializationHookMap, DeserializationHook>();
    }
}

public partial class JsonTypeInfo<T>
{
    partial void OnDeserialize() => EnsureDeserializationConfiguredForRead();
}
