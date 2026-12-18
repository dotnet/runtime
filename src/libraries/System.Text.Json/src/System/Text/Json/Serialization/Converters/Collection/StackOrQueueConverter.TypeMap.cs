// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json.Serialization.Metadata;

namespace System.Text.Json.Serialization.Converters;

internal sealed partial class StackOrQueueConverter<TCollection>
{
    static partial void EnsureDeserializationConfigured(JsonTypeInfo typeInfo)
    {
        if (typeInfo.AddMethodDelegate is null)
        {
            typeInfo.EnsureDeserializationConfiguredForRead();
        }
    }
}
