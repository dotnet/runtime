// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

extern alias Original;

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xunit;

using DupType_MapObject = Original.Lib.AliasedName;
using DupType_MapString = Lib.AliasedName;

[assembly: TypeMapAssemblyTarget<MultipleTypeMapAssemblies>("TypeMapLib3")]
[assembly: TypeMapAssemblyTarget<MultipleTypeMapAssemblies>("TypeMapLib4")]

[assembly: TypeMapAssemblyTarget<DuplicateTypeMapEntriesAcrossAssemblies>("TypeMapLib3")]

[assembly: TypeMapAssemblyTarget<UnknownAssemblyReference>("DoesNotExist")]
[assembly: TypeMapAssemblyTarget<BlobOnlyAttributeTypeNames>("TypeMapBlobOnlyLib")]

[assembly: TypeMap<TypicalUseCase>("1", typeof(C1))]
[assembly: TypeMap<TypicalUseCase>("2", typeof(S1))]
[assembly: TypeMap<TypicalUseCase>("3", typeof(Guid))]
[assembly: TypeMap<TypicalUseCase>("4", typeof(object))]

[assembly: TypeMap<object>("1", typeof(string))]
[assembly: TypeMap<string>("1", typeof(string))]
[assembly: TypeMap<int[]>("1", typeof(string))]
[assembly: TypeMap<C1.I1>("1", typeof(string))]
[assembly: TypeMap<C1.I2<int>>("1", typeof(string))]
[assembly: TypeMap<C1.I2<string>>("1", typeof(string))]
[assembly: TypeMap<C2<int>.I1>("1", typeof(string))]
[assembly: TypeMap<C2<int>.I2<int>>("1", typeof(string))]
[assembly: TypeMap<C2<string>.I1>("1", typeof(string))]
[assembly: TypeMap<C2<string>.I2<string>>("1", typeof(string))]

[assembly: TypeMapAssociation<TypicalUseCase>(typeof(C1), typeof(C1))]
[assembly: TypeMapAssociation<TypicalUseCase>(typeof(S1), typeof(S1))]
[assembly: TypeMapAssociation<TypicalUseCase>(typeof(Guid), typeof(C1))]
[assembly: TypeMapAssociation<TypicalUseCase>(typeof(string), typeof(S1))]
[assembly: TypeMapAssociation<TypicalUseCase>(typeof(List<int>), typeof(C1))]
[assembly: TypeMapAssociation<TypicalUseCase>(typeof(List<>), typeof(S1))]
[assembly: TypeMapAssociation<TypicalUseCase>(typeof(C1.I1), typeof(C1))]
[assembly: TypeMapAssociation<TypicalUseCase>(typeof(C1.I2<int>), typeof(S1))]
[assembly: TypeMapAssociation<TypicalUseCase>(typeof(C2<int>), typeof(C1))]
[assembly: TypeMapAssociation<TypicalUseCase>(typeof(C2<>), typeof(S1))]
[assembly: TypeMapAssociation<TypicalUseCase>(typeof(int[]), typeof(C1))]
[assembly: TypeMapAssociation<TypicalUseCase>(typeof(int*), typeof(S1))]

[assembly: TypeMapAssociation<object>(typeof(object), typeof(string))]
[assembly: TypeMapAssociation<string>(typeof(object), typeof(string))]
[assembly: TypeMapAssociation<int[]>(typeof(object), typeof(string))]
[assembly: TypeMapAssociation<C1.I1>(typeof(object), typeof(string))]
[assembly: TypeMapAssociation<C1.I2<int>>(typeof(object), typeof(string))]
[assembly: TypeMapAssociation<C1.I2<string>>(typeof(object), typeof(string))]
[assembly: TypeMapAssociation<C2<int>.I1>(typeof(object), typeof(string))]
[assembly: TypeMapAssociation<C2<int>.I2<int>>(typeof(object), typeof(string))]
[assembly: TypeMapAssociation<C2<string>.I1>(typeof(object), typeof(string))]
[assembly: TypeMapAssociation<C2<string>.I2<string>>(typeof(object), typeof(string))]

[assembly: TypeMap<InvalidTypeNameKey>(null!, typeof(object))]
[assembly: TypeMapAssociation<InvalidTypeNameKey>(null!, typeof(object))]

[assembly: TypeMap<DuplicateTypeNameKey>("1", typeof(object))]
[assembly: TypeMap<DuplicateTypeNameKey>("1", typeof(object))]

[assembly: TypeMap<DuplicateTypeMapEntriesAcrossAssemblies>("1", typeof(object))]


[assembly: TypeMapAssociation<DuplicateTypeNameKey>(typeof(DupType_MapObject), typeof(object))]
[assembly: TypeMapAssociation<DuplicateTypeNameKey>(typeof(DupType_MapString), typeof(string))]

// Redefine the same type as in the TypeMapLib2 assembly
// This is testing the duplicate type name key for the
// TypeMapAssociation scenario.
namespace Lib
{
    public class AliasedName { }
}

public class TypeMap
{
    [Fact]
    public static void Validate_ExternalTypeMapping()
    {
        Console.WriteLine(nameof(Validate_ExternalTypeMapping));

        IReadOnlyDictionary<string, Type> map = TypeMapping.GetOrCreateExternalTypeMapping<TypicalUseCase>();

        Assert.Equal(typeof(C1), map["1"]);
        Assert.Equal(typeof(S1), map["2"]);
        Assert.Equal(typeof(Guid), map["3"]);
        Assert.Equal(typeof(object), map["4"]);

        Assert.True(map.TryGetValue("1", out Type? _));
        Assert.True(map.TryGetValue("2", out Type? _));
        Assert.True(map.TryGetValue("3", out Type? _));
        Assert.True(map.TryGetValue("4", out Type? _));
        Assert.False(map.TryGetValue("5", out Type? _));
    }

    [Fact]
    public static void Validate_GroupType_Types()
    {
        Console.WriteLine(nameof(Validate_GroupType_Types));

        ValidateExternalTypeMap(TypeMapping.GetOrCreateExternalTypeMapping<object>());
        ValidateExternalTypeMap(TypeMapping.GetOrCreateExternalTypeMapping<string>());
        ValidateExternalTypeMap(TypeMapping.GetOrCreateExternalTypeMapping<int[]>());
        ValidateExternalTypeMap(TypeMapping.GetOrCreateExternalTypeMapping<C1.I1>());
        ValidateExternalTypeMap(TypeMapping.GetOrCreateExternalTypeMapping<C1.I2<int>>());
        ValidateExternalTypeMap(TypeMapping.GetOrCreateExternalTypeMapping<C1.I2<string>>());
        ValidateExternalTypeMap(TypeMapping.GetOrCreateExternalTypeMapping<C2<int>.I1>());
        ValidateExternalTypeMap(TypeMapping.GetOrCreateExternalTypeMapping<C2<int>.I2<int>>());
        ValidateExternalTypeMap(TypeMapping.GetOrCreateExternalTypeMapping<C2<string>.I1>());
        ValidateExternalTypeMap(TypeMapping.GetOrCreateExternalTypeMapping<C2<string>.I2<string>>());

        ValidateProxyTypeMap(TypeMapping.GetOrCreateProxyTypeMapping<object>());
        ValidateProxyTypeMap(TypeMapping.GetOrCreateProxyTypeMapping<string>());
        ValidateProxyTypeMap(TypeMapping.GetOrCreateProxyTypeMapping<int[]>());
        ValidateProxyTypeMap(TypeMapping.GetOrCreateProxyTypeMapping<C1.I1>());
        ValidateProxyTypeMap(TypeMapping.GetOrCreateProxyTypeMapping<C1.I2<int>>());
        ValidateProxyTypeMap(TypeMapping.GetOrCreateProxyTypeMapping<C1.I2<string>>());
        ValidateProxyTypeMap(TypeMapping.GetOrCreateProxyTypeMapping<C2<int>.I1>());
        ValidateProxyTypeMap(TypeMapping.GetOrCreateProxyTypeMapping<C2<int>.I2<int>>());
        ValidateProxyTypeMap(TypeMapping.GetOrCreateProxyTypeMapping<C2<string>.I1>());
        ValidateProxyTypeMap(TypeMapping.GetOrCreateProxyTypeMapping<C2<string>.I2<string>>());

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ValidateExternalTypeMap(IReadOnlyDictionary<string, Type> map)
        {
            Assert.Equal(typeof(string), map["1"]);
            Assert.False(map.TryGetValue("2", out Type? _));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ValidateProxyTypeMap(IReadOnlyDictionary<Type, Type> map)
        {
            Assert.Equal(typeof(string), map[typeof(object)]);
            Assert.False(map.TryGetValue(typeof(string), out Type? _));
        }
    }

    [Fact]
    public static void Validate_ProxyTypeMapping()
    {
        Console.WriteLine(nameof(Validate_ProxyTypeMapping));

        IReadOnlyDictionary<Type, Type> map = TypeMapping.GetOrCreateProxyTypeMapping<TypicalUseCase>();

        // Need to use `new`, not just `typeof` due to trimming rules: https://github.com/dotnet/runtime/blob/550c960396d3bba1a83198d0a3ac24109124e82d/docs/design/features/typemap.md#type-map-entry-trimming-rules
        Assert.Equal(typeof(C1), map[new C1().GetType()]);
        Assert.Equal(typeof(S1), map[((object)default(S1)).GetType()]);
        Assert.Equal(typeof(C1), map[((object)default(Guid)).GetType()]);
        Assert.Equal(typeof(S1), map["".GetType()]);
        Assert.Equal(typeof(C1), map[new List<int>().GetType()]);
        Assert.Equal(typeof(S1), map[typeof(List<>)]);
        Assert.Equal(typeof(C1), map[new C1.I1().GetType()]);
        Assert.Equal(typeof(S1), map[new C1.I2<int>().GetType()]);
        Assert.Equal(typeof(C1), map[new C2<int>().GetType()]);
        Assert.Equal(typeof(S1), map[typeof(C2<>)]);
        Assert.Equal(typeof(C1), map[new int[1].GetType()]);
        Assert.Equal(typeof(S1), map[typeof(int*)]);

        Assert.True(map.TryGetValue(typeof(C1), out Type? _));
        Assert.True(map.TryGetValue(typeof(S1), out Type? _));
        Assert.True(map.TryGetValue(typeof(Guid), out Type? _));
        Assert.True(map.TryGetValue(typeof(string), out Type? _));
        Assert.True(map.TryGetValue(typeof(List<int>), out Type? _));
        Assert.True(map.TryGetValue(typeof(List<>), out Type? _));
        Assert.True(map.TryGetValue(typeof(C1.I1), out Type? _));
        Assert.True(map.TryGetValue(typeof(C1.I2<int>), out Type? _));
        Assert.True(map.TryGetValue(typeof(C2<int>), out Type? _));
        Assert.True(map.TryGetValue(typeof(C2<>), out Type? _));
        Assert.True(map.TryGetValue(typeof(int[]), out Type? _));
        Assert.True(map.TryGetValue(typeof(int*), out Type? _));

        // Validate strict type mapping, no implicit conversions.
        Assert.False(map.TryGetValue(typeof(object), out Type? _));
        Assert.False(map.TryGetValue(typeof(void*), out Type? _));
        Assert.False(map.TryGetValue(typeof(IntPtr), out Type? _));
    }

    [Fact]
    public static void Validate_ExternalTypeMapping_DuplicateTypeKey()
    {
        Console.WriteLine(nameof(Validate_ExternalTypeMapping_DuplicateTypeKey));

        AssertExtensions.ThrowsAny<ArgumentException, BadImageFormatException>(() => TypeMapping.GetOrCreateExternalTypeMapping<DuplicateTypeNameKey>());

        AssertExtensions.ThrowsAny<ArgumentException, BadImageFormatException>(() => TypeMapping.GetOrCreateExternalTypeMapping<DuplicateTypeMapEntriesAcrossAssemblies>());
    }

    [Fact]
    public static void Validate_ProxyTypeMapping_DuplicateTypeKey()
    {
        Console.WriteLine(nameof(Validate_ProxyTypeMapping_DuplicateTypeKey));

        IReadOnlyDictionary<Type, Type> map = TypeMapping.GetOrCreateProxyTypeMapping<DuplicateTypeNameKey>();

        Assert.Equal(typeof(object), map[new DupType_MapObject().GetType()]);
        Assert.Equal(typeof(string), map[new DupType_MapString().GetType()]);
    }

    [Fact]
    public static void Validate_ExternalTypeMapping_NotSupportedMethods()
    {
        Console.WriteLine(nameof(Validate_ExternalTypeMapping_NotSupportedMethods));

        IReadOnlyDictionary<string, Type> map = TypeMapping.GetOrCreateExternalTypeMapping<TypicalUseCase>();

        Assert.Throws<NotSupportedException>(() => map.Keys);
        Assert.Throws<NotSupportedException>(() => map.Values);
        Assert.Throws<NotSupportedException>(() => map.Count);
        Assert.Throws<NotSupportedException>(() => map.ContainsKey("1"));
        Assert.Throws<NotSupportedException>(() => map.GetEnumerator());
        Assert.Throws<NotSupportedException>(() => ((System.Collections.IEnumerable)map).GetEnumerator());
    }

    [Fact]
    public static void Validate_ProxyTypeMapping_NotSupportedMethods()
    {
        Console.WriteLine(nameof(Validate_ProxyTypeMapping_NotSupportedMethods));

        IReadOnlyDictionary<Type, Type> map = TypeMapping.GetOrCreateProxyTypeMapping<TypicalUseCase>();

        Assert.Throws<NotSupportedException>(() => map.Keys);
        Assert.Throws<NotSupportedException>(() => map.Values);
        Assert.Throws<NotSupportedException>(() => map.Count);
        Assert.Throws<NotSupportedException>(() => map.ContainsKey(typeof(C1)));
        Assert.Throws<NotSupportedException>(() => map.GetEnumerator());
        Assert.Throws<NotSupportedException>(() => ((System.Collections.IEnumerable)map).GetEnumerator());
    }

    [Fact]
    public static void Validate_CrossAssemblyResolution()
    {
        Console.WriteLine(nameof(Validate_CrossAssemblyResolution));

        {
            IReadOnlyDictionary<string, Type> map = TypeMapping.GetOrCreateExternalTypeMapping<MultipleTypeMapAssemblies>();
            Assert.Equal(typeof(object), map["1"]);
            Assert.Equal(typeof(string), map["2"]);
            Assert.Equal(typeof(object), map["3"]);
            Assert.Equal(typeof(string), map["4"]);
        }

        {
            IReadOnlyDictionary<Type, Type> map = TypeMapping.GetOrCreateProxyTypeMapping<MultipleTypeMapAssemblies>();
            Assert.Equal(typeof(string), map[typeof(object)]);
            Assert.Equal(typeof(object), map[typeof(string)]);
            Assert.Equal(typeof(string), map[typeof(C1)]);
            Assert.Equal(typeof(object), map[typeof(S1)]);
        }
    }

    [Fact]
    public static void Validate_MissingAssemblyTarget()
    {
        Console.WriteLine(nameof(Validate_MissingAssemblyTarget));

        Assert.Throws<FileNotFoundException>(() => TypeMapping.GetOrCreateExternalTypeMapping<UnknownAssemblyReference>());
        Assert.Throws<FileNotFoundException>(() => TypeMapping.GetOrCreateProxyTypeMapping<UnknownAssemblyReference>());
    }

    [Fact]
    public static void Validate_MissingAssemblyTarget_DoesNotAffectGroupsWithoutTargets()
    {
        // Validates that groups without TypeMapAssemblyTarget attributes (like TypicalUseCase)
        // still work correctly alongside groups with failing targets (like UnknownAssemblyReference).
        // In R2R, groups without assembly targets must have their precached entry emitted so the
        // runtime doesn't unnecessarily fall back to attribute scanning.
        Console.WriteLine(nameof(Validate_MissingAssemblyTarget_DoesNotAffectGroupsWithoutTargets));

        Assert.Throws<FileNotFoundException>(() => TypeMapping.GetOrCreateExternalTypeMapping<UnknownAssemblyReference>());

        IReadOnlyDictionary<string, Type> externalMap = TypeMapping.GetOrCreateExternalTypeMapping<TypicalUseCase>();
        Assert.Equal(typeof(C1), externalMap["1"]);
        Assert.Equal(typeof(S1), externalMap["2"]);

        IReadOnlyDictionary<Type, Type> proxyMap = TypeMapping.GetOrCreateProxyTypeMapping<TypicalUseCase>();
        Assert.Equal(typeof(C1), proxyMap[new C1().GetType()]);
        Assert.Equal(typeof(S1), proxyMap[((object)default(S1)).GetType()]);

        // When running in R2R mode, verify the R2R image contains TypeMap sections.
        // This confirms CrossGen2 correctly emitted entries for groups without
        // TypeMapAssemblyTarget attributes alongside groups with failed targets.
        string assemblyLocation = typeof(TypeMap).Assembly.Location;
        if (!string.IsNullOrEmpty(assemblyLocation))
        {
            string r2rDumpFile = assemblyLocation + ".r2rdump";
            if (File.Exists(r2rDumpFile))
            {
                string[] lines = File.ReadAllLines(r2rDumpFile);
                bool hasExternalTypeMaps = false;
                bool hasProxyTypeMaps = false;
                bool hasTypeMapAssemblyTargets = false;
                foreach (string line in lines)
                {
                    if (line.Contains("ExternalTypeMaps", StringComparison.Ordinal))
                        hasExternalTypeMaps = true;
                    if (line.Contains("ProxyTypeMaps", StringComparison.Ordinal))
                        hasProxyTypeMaps = true;
                    if (line.Contains("TypeMapAssemblyTargets", StringComparison.Ordinal))
                        hasTypeMapAssemblyTargets = true;
                }
                Assert.True(hasExternalTypeMaps, "R2R image should contain ExternalTypeMaps section");
                Assert.True(hasProxyTypeMaps, "R2R image should contain ProxyTypeMaps section");
                Assert.True(hasTypeMapAssemblyTargets, "R2R image should contain TypeMapAssemblyTargets section");
            }
        }
    }

    [Fact]
    public static void Validate_BlobOnlyAttributeTypeNames()
    {
        Console.WriteLine(nameof(Validate_BlobOnlyAttributeTypeNames));

        IReadOnlyDictionary<string, Type> externalMap = TypeMapping.GetOrCreateExternalTypeMapping<BlobOnlyAttributeTypeNames>();
        Assert.Equal(typeof(C1), externalMap["blob_only_c1"]);
        Assert.Equal(typeof(S1), externalMap["blob_only_s1"]);
        Assert.Equal(typeof(Lib5Type1), externalMap["lib5_type1"]);
        Assert.True(externalMap.TryGetValue("lib5_type1", out Type? cachedExternalType));
        Assert.Equal(typeof(Lib5Type1), cachedExternalType);

        IReadOnlyDictionary<Type, Type> proxyMap = TypeMapping.GetOrCreateProxyTypeMapping<BlobOnlyAttributeTypeNames>();
        Assert.Equal(typeof(S1), proxyMap[typeof(C1)]);
        Assert.Equal(typeof(C1), proxyMap[typeof(S1)]);
        Assert.Equal(typeof(Lib5Proxy1), proxyMap[new Lib5Type1().GetType()]);
        Assert.Equal(typeof(C1), proxyMap[new DupType_MapObject().GetType()]);
        Assert.Equal(typeof(S1), proxyMap[new DupType_MapString().GetType()]);
        Assert.True(proxyMap.TryGetValue(typeof(Lib5Type1), out Type? cachedProxyType));
        Assert.Equal(typeof(Lib5Proxy1), cachedProxyType);
    }

    [Fact]
    public static void Validate_EmptyOrInvalidMappings()
    {
        Console.WriteLine(nameof(Validate_EmptyOrInvalidMappings));

        AssertExtensions.ThrowsAny<COMException, BadImageFormatException>(() => TypeMapping.GetOrCreateExternalTypeMapping<InvalidTypeNameKey>());
        AssertExtensions.ThrowsAny<COMException, BadImageFormatException>(() => TypeMapping.GetOrCreateProxyTypeMapping<InvalidTypeNameKey>());
    }

    [ConditionalFact(typeof(ValidateNoTypeMapEntries), nameof(ValidateNoTypeMapEntries.HasR2RDumpFile))]
    public static void NoTypeMapEntriesInR2RImageWhenNoTypeMapsDefined()
    {
        Console.WriteLine(nameof(NoTypeMapEntriesInR2RImageWhenNoTypeMapsDefined));

        ValidateNoTypeMapEntries.VerifyNoTypeMapSections();
    }

    [Fact]
    public static void Validate_ValueBased_ExternalTypeMapping()
    {
        Console.WriteLine(nameof(Validate_ValueBased_ExternalTypeMapping));

        IReadOnlyDictionary<string, int> intMap = TypeMapping.GetOrCreateExternalTypeMapping<ValueRootHolder, int>();
        Assert.Equal(10, intMap["root-uncond"]);
        Assert.Equal(20, intMap["multi-1"]);
        Assert.Equal(20, intMap["multi-2"]);
        Assert.Equal(30, intMap["or-key"]);
        Assert.Equal(300, intMap["lib3-ext"]);
        Assert.Equal(400, intMap["lib4-ext"]);
        Assert.Equal(777, intMap["blob-ext"]);
        Assert.False(intMap.TryGetValue("missing", out _));
        Assert.False(intMap.TryGetValue("ignored-instance", out _));
        Assert.False(intMap.TryGetValue("ignored-param", out _));
        Assert.False(intMap.TryGetValue("ignored-generic", out _));
        Assert.Throws<KeyNotFoundException>(() => _ = intMap["missing"]);
        Assert.Throws<ArgumentNullException>(() => intMap.TryGetValue(null!, out _));

        IReadOnlyDictionary<string, string?> strMap = TypeMapping.GetOrCreateExternalTypeMapping<ValueRootHolder, string?>();
        Assert.Equal("hello", strMap["str-val"]);
        Assert.Null(strMap["null-val"]);
        Assert.Equal("from-lib3", strMap["lib3-str"]);
        Assert.False(strMap.TryGetValue("root-uncond", out _));

        IReadOnlyDictionary<string, ValuePayload> structMap = TypeMapping.GetOrCreateExternalTypeMapping<ValueRootHolder, ValuePayload>();
        ValuePayload payload = structMap["payload"];
        Assert.Equal(42, payload.Number);
        Assert.Equal("tag", payload.Tag);
    }

    [Fact]
    public static void Validate_ValueBased_ProxyTypeMapping()
    {
        Console.WriteLine(nameof(Validate_ValueBased_ProxyTypeMapping));

        IReadOnlyDictionary<Type, int> proxyMap = TypeMapping.GetOrCreateProxyTypeMapping<ValueRootHolder, int>();

        _ = new C1();
        _ = (object)default(S1);
        _ = (object)default(Guid);
        _ = new List<int>();
        _ = new int[1];

        Assert.Equal(300, proxyMap[typeof(C1)]);
        Assert.Equal(400, proxyMap[typeof(S1)]);
        Assert.Equal(50, proxyMap[typeof(Guid)]);
        Assert.Equal(60, proxyMap[typeof(List<int>)]);
        Assert.Equal(70, proxyMap[typeof(List<>)]);
        Assert.Equal(80, proxyMap[typeof(int[])]);
        Assert.Equal(90, proxyMap[typeof(int*)]);
        Assert.False(proxyMap.TryGetValue(typeof(double), out _));
        Assert.Throws<KeyNotFoundException>(() => _ = proxyMap[typeof(double)]);
        Assert.Throws<ArgumentNullException>(() => proxyMap.TryGetValue(null!, out _));
    }

    [Fact]
    public static void Validate_ValueBased_OptionalAssemblyAndHashCollisions()
    {
        Console.WriteLine(nameof(Validate_ValueBased_OptionalAssemblyAndHashCollisions));

        _ = new DupType_MapObject();
        _ = new DupType_MapString();

        // BlobOnlyValueHolder has an entry for 'Lib.AliasedName, NonExistentOptionalAssembly' in the same hash bucket
        // as DupType_MapObject and DupType_MapString, and ValueRootHolder also has a [TypeMapTypeTarget] to a missing assembly.
        IReadOnlyDictionary<Type, int> proxyMap = TypeMapping.GetOrCreateProxyTypeMapping<ValueRootHolder, int>();
        Assert.Equal(222, proxyMap[typeof(DupType_MapObject)]);
        Assert.Equal(111, proxyMap[typeof(DupType_MapString)]);
    }

    [Fact]
    public static void Validate_ValueBased_GenericHoldersAndEmptyHolders()
    {
        Console.WriteLine(nameof(Validate_ValueBased_GenericHoldersAndEmptyHolders));

        IReadOnlyDictionary<string, int> genericIntMap = TypeMapping.GetOrCreateExternalTypeMapping<GenericValueHolder<int>, int>();
        Assert.Equal(0, genericIntMap["default"]);

        IReadOnlyDictionary<string, string?> genericStrMap = TypeMapping.GetOrCreateExternalTypeMapping<GenericValueHolder<string>, string?>();
        Assert.Null(genericStrMap["default"]);

        IReadOnlyDictionary<string, int> emptyMap = TypeMapping.GetOrCreateExternalTypeMapping<int[], int>();
        Assert.False(emptyMap.TryGetValue("any", out _));
    }

    [Fact]
    public static void Validate_ValueBased_NotSupportedAndErrorCases()
    {
        Console.WriteLine(nameof(Validate_ValueBased_NotSupportedAndErrorCases));

        IReadOnlyDictionary<string, int> extMap = TypeMapping.GetOrCreateExternalTypeMapping<ValueRootHolder, int>();
        Assert.Throws<NotSupportedException>(() => _ = extMap.Keys);
        Assert.Throws<NotSupportedException>(() => _ = extMap.Values);
        Assert.Throws<NotSupportedException>(() => _ = extMap.Count);
        Assert.Throws<NotSupportedException>(() => extMap.ContainsKey("root-uncond"));
        Assert.Throws<NotSupportedException>(() => extMap.GetEnumerator());
        Assert.Throws<NotSupportedException>(() => ((System.Collections.IEnumerable)extMap).GetEnumerator());

        IReadOnlyDictionary<Type, int> proxyMap = TypeMapping.GetOrCreateProxyTypeMapping<ValueRootHolder, int>();
        Assert.Throws<NotSupportedException>(() => _ = proxyMap.Keys);
        Assert.Throws<NotSupportedException>(() => _ = proxyMap.Values);
        Assert.Throws<NotSupportedException>(() => _ = proxyMap.Count);
        Assert.Throws<NotSupportedException>(() => proxyMap.ContainsKey(typeof(C1)));
        Assert.Throws<NotSupportedException>(() => proxyMap.GetEnumerator());
        Assert.Throws<NotSupportedException>(() => ((System.Collections.IEnumerable)proxyMap).GetEnumerator());

        AssertExtensions.ThrowsAny<ArgumentException, BadImageFormatException>(() => TypeMapping.GetOrCreateExternalTypeMapping<DuplicateValueExternalHolder, int>());
        AssertExtensions.ThrowsAny<COMException, BadImageFormatException>(() => TypeMapping.GetOrCreateExternalTypeMapping<InvalidNullValueKeyHolder, int>());
        AssertExtensions.ThrowsAny<COMException, BadImageFormatException>(() => TypeMapping.GetOrCreateProxyTypeMapping<InvalidNullValueKeyHolder, int>());
    }
}

public readonly struct ValuePayload(int number, string tag)
{
    public int Number { get; } = number;
    public string Tag { get; } = tag;
}

[TypeMapTypeTarget(typeof(Lib3ValueHolder))]
[TypeMapTypeTarget("BlobOnlyValueHolder, TypeMapBlobOnlyLib")]
[TypeMapTypeTarget("MissingOptionalHolder, NonExistentOptionalAssembly")]
public class ValueRootHolder
{
    [TypeMap("root-uncond")]
    public static int GetRootUncond() => 10;

    [TypeMap("multi-1")]
    [TypeMap("multi-2")]
    private static int GetMulti() => 20;

    [TypeMap("or-key", typeof(C1), typeof(S1))]
    [TypeMap("or-key", typeof(Guid))]
    internal static int GetOrKey() => 30;

    [TypeMap("str-val")]
    public static string? GetStr() => "hello";

    [TypeMap("null-val")]
    public static string? GetNullStr() => null;

    [TypeMap("payload")]
    public static ValuePayload GetPayload() => new ValuePayload(42, "tag");

    [TypeMapAssociation(typeof(Guid), typeof(C1))]
    [TypeMapAssociation(typeof(Guid), typeof(S1))]
    public static int GetGuidProxy() => 50;

    [TypeMapAssociation(typeof(List<int>))]
    public static int GetListIntProxy() => 60;

    [TypeMapAssociation(typeof(List<>))]
    public static int GetOpenListProxy() => 70;

    [TypeMapAssociation(typeof(int[]))]
    public static int GetIntArrayProxy() => 80;

    [TypeMapAssociation(typeof(int*))]
    public static int GetIntPtrProxy() => 90;

    [TypeMap("ignored-instance")]
    public int IgnoredInstance() => -1;

    [TypeMap("ignored-param")]
    public static int IgnoredWithParam(int x) => x;

    [TypeMap("ignored-generic")]
    public static int IgnoredGeneric<T>() => -1;
}

public class GenericValueHolder<T>
{
    [TypeMap("default")]
    public static T? GetDefault() => default;
}

public class DuplicateValueExternalHolder
{
    [TypeMap("dup")]
    public static int First() => 1;

    [TypeMap("dup")]
    public static int Second() => 2;
}

public class InvalidNullValueKeyHolder
{
    [TypeMap(null!)]
    [TypeMapAssociation(null!)]
    public static int Broken() => 0;
}
