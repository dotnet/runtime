// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if NETFRAMEWORK || NET
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;

namespace System.Text.Json.Serialization.Metadata;

internal sealed partial class ReflectionEmitMemberAccessor
{
    public override Action<TCollection, object?> CreateAddMethodDelegate<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)] TCollection>() =>
        CreateDelegate<Action<TCollection, object?>>(CreateAddMethodDelegate(typeof(TCollection)));

    private static DynamicMethod CreateAddMethodDelegate(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)] Type collectionType)
    {
        // We verified this won't be null when we created the converter that calls this method.
        MethodInfo realMethod = (collectionType.GetMethod("Push") ?? collectionType.GetMethod("Enqueue"))!;

        var dynamicMethod = new DynamicMethod(
            realMethod.Name,
            typeof(void),
            new[] { collectionType, typeof(object) },
            typeof(ReflectionEmitMemberAccessor).Module,
            skipVisibility: true);

        ILGenerator generator = dynamicMethod.GetILGenerator();

        generator.Emit(OpCodes.Ldarg_0);
        generator.Emit(OpCodes.Ldarg_1);
        generator.Emit(OpCodes.Callvirt, realMethod);
        generator.Emit(OpCodes.Ret);

        return dynamicMethod;
    }

    public override Func<IEnumerable<TElement>, TCollection> CreateImmutableEnumerableCreateRangeDelegate<TCollection, TElement>() =>
        CreateDelegate<Func<IEnumerable<TElement>, TCollection>>(
            CreateImmutableEnumerableCreateRangeDelegate(typeof(TCollection), typeof(TElement), typeof(IEnumerable<TElement>)));

    private static DynamicMethod CreateImmutableEnumerableCreateRangeDelegate(Type collectionType, Type elementType, Type enumerableType)
    {
        MethodInfo realMethod = collectionType.GetImmutableEnumerableCreateRangeMethod(elementType);

        var dynamicMethod = new DynamicMethod(
            realMethod.Name,
            collectionType,
            new[] { enumerableType },
            typeof(ReflectionEmitMemberAccessor).Module,
            skipVisibility: true);

        ILGenerator generator = dynamicMethod.GetILGenerator();

        generator.Emit(OpCodes.Ldarg_0);
        generator.Emit(OpCodes.Call, realMethod);
        generator.Emit(OpCodes.Ret);

        return dynamicMethod;
    }

    public override Func<IEnumerable<KeyValuePair<TKey, TValue>>, TCollection> CreateImmutableDictionaryCreateRangeDelegate<TCollection, TKey, TValue>() =>
        CreateDelegate<Func<IEnumerable<KeyValuePair<TKey, TValue>>, TCollection>>(
            CreateImmutableDictionaryCreateRangeDelegate(typeof(TCollection), typeof(TKey), typeof(TValue), typeof(IEnumerable<KeyValuePair<TKey, TValue>>)));

    private static DynamicMethod CreateImmutableDictionaryCreateRangeDelegate(Type collectionType, Type keyType, Type valueType, Type enumerableType)
    {
        MethodInfo realMethod = collectionType.GetImmutableDictionaryCreateRangeMethod(keyType, valueType);

        var dynamicMethod = new DynamicMethod(
            realMethod.Name,
            collectionType,
            new[] { enumerableType },
            typeof(ReflectionEmitMemberAccessor).Module,
            skipVisibility: true);

        ILGenerator generator = dynamicMethod.GetILGenerator();

        generator.Emit(OpCodes.Ldarg_0);
        generator.Emit(OpCodes.Call, realMethod);
        generator.Emit(OpCodes.Ret);

        return dynamicMethod;
    }
}
#endif
