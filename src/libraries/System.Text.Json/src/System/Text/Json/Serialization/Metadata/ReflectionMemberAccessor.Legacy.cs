// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json.Reflection;

namespace System.Text.Json.Serialization.Metadata;

internal sealed partial class ReflectionMemberAccessor
{
    public override Action<TCollection, object?> CreateAddMethodDelegate<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)] TCollection>()
    {
        Type collectionType = typeof(TCollection);

        // We verified this won't be null when we created the converter for the collection type.
        MethodInfo addMethod = (collectionType.GetMethod("Push") ?? collectionType.GetMethod("Enqueue"))!;
#if NET
        MethodInvoker invoker = MethodInvoker.Create(addMethod);
        return (collection, element) => invoker.Invoke(collection, element);
#else
        return (collection, element) => addMethod.InvokeNoWrapExceptions(collection, new object?[] { element });
#endif
    }

    public override Func<IEnumerable<TElement>, TCollection> CreateImmutableEnumerableCreateRangeDelegate<TCollection, TElement>()
    {
        MethodInfo createRange = typeof(TCollection).GetImmutableEnumerableCreateRangeMethod(typeof(TElement));
        return (Func<IEnumerable<TElement>, TCollection>)createRange.CreateDelegate(
            typeof(Func<IEnumerable<TElement>, TCollection>));
    }

    public override Func<IEnumerable<KeyValuePair<TKey, TValue>>, TCollection> CreateImmutableDictionaryCreateRangeDelegate<TCollection, TKey, TValue>()
    {
        MethodInfo createRange = typeof(TCollection).GetImmutableDictionaryCreateRangeMethod(typeof(TKey), typeof(TValue));
        return (Func<IEnumerable<KeyValuePair<TKey, TValue>>, TCollection>)createRange.CreateDelegate(
            typeof(Func<IEnumerable<KeyValuePair<TKey, TValue>>, TCollection>));
    }
}
