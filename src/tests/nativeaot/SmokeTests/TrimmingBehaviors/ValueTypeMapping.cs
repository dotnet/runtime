// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

#pragma warning disable IL2026 // TypeMapping and conditional TypeMap/TypeMapAssociation require unreferenced code

internal static unsafe class ValueTypeMapping
{
    public sealed class Widget(string label)
    {
        public string Label { get; } = label;
    }

    public struct NestedData
    {
        public int Count;
        public string Label;
    }

    public struct MixedStructValue
    {
        public delegate*<int, int, int> Combine;
        public nint ExtraFn;
        public string Name;
        public Type ReflectedType;
        public Widget FrozenWidget;
        public Guid Id;
        public NestedData Nested;
        public byte Tag;
    }

    public sealed class PreinitReflectedMarker;
    public sealed class UsedTrimTargetA;
    public sealed class UsedTrimTargetB;
    public sealed class UnusedTrimTarget;
    public sealed class InstantiatedProxySource;
    public sealed class InstantiatedProxySourceConditionalKept;
    public sealed class InstantiatedProxySourceConditionalTrimmed;
    public sealed class UninstantiatedProxySource;

    public static class FrozenProvider
    {
        public static readonly Widget SharedWidget = new Widget("shared-frozen");
    }

    private static int Add(int a, int b) => a + b;
    private static int Mul(int a, int b) => a * b;

    [TypeMapTypeTarget(typeof(ChainedHolder))]
    [TypeMapTypeTarget("ValueTypeMapping+StringLinkedHolder")]
    [TypeMapTypeTarget("NonExistentHolder, MissingOptionalAssembly")]
    private sealed class RootStructHolder
    {
        public static int PreinitCalls;
        public static int FallbackCalls;

        [TypeMap("preinit-struct")]
        [TypeMap("preinit-struct-alias")]
        [TypeMapAssociation(typeof(InstantiatedProxySource))]
        public static MixedStructValue GetPreinitStruct()
        {
            // Evaluated at compile time by TypePreinit; must not increment PreinitCalls if it were compiled,
            // and because writing a static blocks preinit, keep this body pure and check non-reflection visibility.
            return new MixedStructValue
            {
                Combine = &Add,
                ExtraFn = (nint)(delegate*<int, int, int>)&Mul,
                Name = "compiled-at-build",
                ReflectedType = typeof(PreinitReflectedMarker),
                FrozenWidget = FrozenProvider.SharedWidget,
                Id = new Guid(0x12345678, 0x2345, 0x3456, 0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 0x80),
                Nested = new NestedData { Count = 9, Label = "nested-str" },
                Tag = 77,
            };
        }

        [TypeMap("fallback-struct")]
        public static MixedStructValue GetFallbackStruct()
        {
            FallbackCalls++;
            return new MixedStructValue
            {
                Combine = &Add,
                Name = "fallback",
                Tag = (byte)FallbackCalls,
            };
        }

        [TypeMap("and-kept", typeof(UsedTrimTargetA), typeof(UsedTrimTargetB))]
        public static MixedStructValue GetAndKept() => new MixedStructValue { Name = "and-kept", Tag = 1 };

        [TypeMap("and-trimmed", typeof(UsedTrimTargetA), typeof(UnusedTrimTarget))]
        public static MixedStructValue GetAndTrimmed() => new MixedStructValue { Name = "and-trimmed", Tag = 2 };

        [TypeMap("or-kept", typeof(UnusedTrimTarget))]
        [TypeMap("or-kept", typeof(UsedTrimTargetA))]
        public static MixedStructValue GetOrKept() => new MixedStructValue { Name = "or-kept", Tag = 3 };

        [TypeMapAssociation(typeof(InstantiatedProxySourceConditionalKept), typeof(UsedTrimTargetA), typeof(UsedTrimTargetB))]
        public static MixedStructValue GetProxyConditionalKept() => new MixedStructValue { Name = "proxy-cond-kept", Tag = 4 };

        [TypeMapAssociation(typeof(InstantiatedProxySourceConditionalTrimmed), typeof(UsedTrimTargetA), typeof(UnusedTrimTarget))]
        public static MixedStructValue GetProxyConditionalTrimmed() => new MixedStructValue { Name = "proxy-cond-trimmed", Tag = 5 };

        [TypeMapAssociation(typeof(UninstantiatedProxySource))]
        public static MixedStructValue GetProxyUninstantiated() => new MixedStructValue { Name = "proxy-uninst", Tag = 6 };
    }

    [TypeMapTypeTarget(typeof(RootStructHolder))]
    private sealed class ChainedHolder
    {
        [TypeMap("from-chained")]
        public static MixedStructValue GetFromChained() => new MixedStructValue { Name = "chained", Tag = 11 };
    }

    private sealed class StringLinkedHolder
    {
        [TypeMap("from-string-target")]
        public static MixedStructValue GetFromStringTarget() => new MixedStructValue { Name = "string-linked", Tag = 12 };
    }

    private abstract class PureAbstractPreinitHolder
    {
        [TypeMap("static-holder-entry")]
        public static MixedStructValue GetStaticHolderEntry()
            => new MixedStructValue { Name = "from-static-holder", FrozenWidget = FrozenProvider.SharedWidget, Tag = 99 };
    }

    private sealed class PureSealedPreinitHolder
    {
        [TypeMap("sealed-holder-entry")]
        public static MixedStructValue GetSealedHolderEntry()
            => new MixedStructValue { Name = "from-sealed-holder", FrozenWidget = FrozenProvider.SharedWidget, Tag = 100 };
    }

    private sealed class ReferenceHolder
    {
        public static readonly Widget OwnFrozenWidget = new Widget("own-holder-frozen");

        [TypeMap("null-ref")]
        public static object? GetNull() => null;

        [TypeMap("str-ref")]
        public static object? GetString() => "literal-string";

        [TypeMap("type-ref")]
        public static object? GetTypeObj() => typeof(int[]);

        [TypeMap("external-static")]
        public static object? GetExternalStatic() => FrozenProvider.SharedWidget;

        [TypeMap("own-static")]
        public static object? GetOwnStatic() => OwnFrozenWidget;

        [TypeMap("alloc-per-call")]
        public static object? GetFreshAllocation() => new Widget("fresh");
    }

    private sealed class NonBeforeFieldInitHolder
    {
        public static bool CctorExecuted;

        static NonBeforeFieldInitHolder()
        {
            if (Environment.TickCount64 != -1)
            {
                CctorExecuted = true;
            }
        }

        [TypeMap("non-bfi")]
        public static int GetValue() => 42;
    }

    private sealed class GenericHolder<T>
    {
        [TypeMap("kind")]
        public static int GetSizeOrMarker() => typeof(T).IsValueType ? 1 : 2;
    }

    public static int Run()
    {
        SimulateDynamicTypeChecks(GetZero());

        _ = new InstantiatedProxySource();
        _ = new InstantiatedProxySourceConditionalKept();
        _ = new InstantiatedProxySourceConditionalTrimmed();

        IReadOnlyDictionary<string, MixedStructValue> extMap = TypeMapping.GetOrCreateExternalTypeMapping<RootStructHolder, MixedStructValue>();

        MixedStructValue pre = extMap["preinit-struct"];
        MixedStructValue preAlias = extMap["preinit-struct-alias"];
        if (pre.Combine(10, 20) != 30
            || ((delegate*<int, int, int>)pre.ExtraFn)(6, 7) != 42
            || pre.Name != "compiled-at-build"
            || pre.ReflectedType != GetTypeUnanalyzed("ValueTypeMapping+PreinitReflectedMarker")
            || !ReferenceEquals(pre.FrozenWidget, FrozenProvider.SharedWidget)
            || pre.Id != new Guid(0x12345678, 0x2345, 0x3456, 0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 0x80)
            || pre.Nested.Count != 9
            || pre.Nested.Label != "nested-str"
            || pre.Tag != 77
            || preAlias.Tag != 77)
        {
            Console.WriteLine("Preinitialized struct contents mismatch.");
            return 1;
        }

        IReadOnlyDictionary<string, MixedStructValue> pureAbstractMap = TypeMapping.GetOrCreateExternalTypeMapping<PureAbstractPreinitHolder, MixedStructValue>();
        MixedStructValue staticVal = pureAbstractMap["static-holder-entry"];
        if (staticVal.Name != "from-static-holder" || !ReferenceEquals(staticVal.FrozenWidget, FrozenProvider.SharedWidget) || staticVal.Tag != 99)
        {
            Console.WriteLine("Pure abstract preinitialized holder value mismatch.");
            return 2;
        }

        IReadOnlyDictionary<string, MixedStructValue> pureSealedMap = TypeMapping.GetOrCreateExternalTypeMapping<PureSealedPreinitHolder, MixedStructValue>();
        MixedStructValue sealedVal = pureSealedMap["sealed-holder-entry"];
        if (sealedVal.Name != "from-sealed-holder" || !ReferenceEquals(sealedVal.FrozenWidget, FrozenProvider.SharedWidget) || sealedVal.Tag != 100)
        {
            Console.WriteLine("Pure sealed preinitialized holder value mismatch.");
            return 2;
        }

        // Holder types whose entry methods all preinitialize (including root holders) must not become reflection-visible.
        if (GetTypeUnanalyzed("ValueTypeMapping+PureAbstractPreinitHolder") is not null
            || GetTypeUnanalyzed("ValueTypeMapping+PureSealedPreinitHolder") is not null
            || GetTypeUnanalyzed("ValueTypeMapping+ChainedHolder") is not null
            || GetTypeUnanalyzed("ValueTypeMapping+StringLinkedHolder") is not null)
        {
            Console.WriteLine("Pure preinit holder unexpectedly became reflection-visible.");
            return 2;
        }

        MixedStructValue fb1 = extMap["fallback-struct"];
        MixedStructValue fb2 = extMap["fallback-struct"];
        if (fb1.Tag != 1 || fb2.Tag != 2 || RootStructHolder.FallbackCalls != 2 || fb1.Combine(3, 4) != 7)
        {
            Console.WriteLine("Fallback struct invocation failed.");
            return 3;
        }

        if (extMap["and-kept"].Tag != 1
            || extMap.TryGetValue("and-trimmed", out _)
            || extMap["or-kept"].Tag != 3
            || extMap["from-chained"].Tag != 11
            || extMap["from-string-target"].Tag != 12)
        {
            Console.WriteLine("External trimming / holder traversal mismatch.");
            return 4;
        }

        IReadOnlyDictionary<Type, MixedStructValue> proxyMap = TypeMapping.GetOrCreateProxyTypeMapping<RootStructHolder, MixedStructValue>();
        if (proxyMap[typeof(InstantiatedProxySource)].Tag != 77
            || proxyMap[typeof(InstantiatedProxySourceConditionalKept)].Tag != 4
            || proxyMap.TryGetValue(typeof(InstantiatedProxySourceConditionalTrimmed), out _)
            || proxyMap.TryGetValue(typeof(UninstantiatedProxySource), out _))
        {
            Console.WriteLine("Proxy trimming mismatch.");
            return 5;
        }

        IReadOnlyDictionary<string, object?> refMap = TypeMapping.GetOrCreateExternalTypeMapping<ReferenceHolder, object?>();
        if (refMap["null-ref"] is not null
            || (string?)refMap["str-ref"] != "literal-string"
            || (Type?)refMap["type-ref"] != typeof(int[])
            || !ReferenceEquals(refMap["external-static"], FrozenProvider.SharedWidget)
            || !ReferenceEquals(refMap["own-static"], ReferenceHolder.OwnFrozenWidget))
        {
            Console.WriteLine("Preinitialized reference values mismatch.");
            return 6;
        }

        object? alloc1 = refMap["alloc-per-call"];
        object? alloc2 = refMap["alloc-per-call"];
        if (alloc1 is not Widget { Label: "fresh" } || alloc2 is not Widget { Label: "fresh" } || ReferenceEquals(alloc1, alloc2))
        {
            Console.WriteLine("Allocated reference fallback mismatch.");
            return 7;
        }

        IReadOnlyDictionary<string, int> nonBfiMap = TypeMapping.GetOrCreateExternalTypeMapping<NonBeforeFieldInitHolder, int>();
        if (nonBfiMap["non-bfi"] != 42 || !NonBeforeFieldInitHolder.CctorExecuted)
        {
            Console.WriteLine("Non-beforefieldinit cctor fallback mismatch.");
            return 8;
        }

        if (TypeMapping.GetOrCreateExternalTypeMapping<GenericHolder<int>, int>()["kind"] != 1
            || TypeMapping.GetOrCreateExternalTypeMapping<GenericHolder<string>, int>()["kind"] != 2)
        {
            Console.WriteLine("Generic holder canonical entrypoint mismatch.");
            return 9;
        }

        return 100;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int GetZero() => 0;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type? GetTypeUnanalyzed(string name) => Type.GetType(name, throwOnError: false);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SimulateDynamicTypeChecks(int flag)
    {
        if (flag != 0)
        {
            object? obj = GetUnknownObject();
            if (obj is UsedTrimTargetA)
                Console.WriteLine("A");
            if (obj is UsedTrimTargetB)
                Console.WriteLine("B");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object? GetUnknownObject() => new object();
}
