// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Mono.Linker.Tests.Cases.Expectations.Assertions;
using Mono.Linker.Tests.Cases.Expectations.Metadata;
using Mono.Linker.Tests.Cases.Reflection.Dependencies;

namespace Mono.Linker.Tests.Cases.Reflection
{
    [SetupCompileBefore("optionalstub.dll", new[] { "Dependencies/ValueTypeMapOptionalStub.cs" }, defines: new[] { "OPTIONAL_STUB_ONLY" }, removeFromLinkerInput: true)]
    [SetupLinkAttributesFile("ValueTypeMapLinkAttributes.xml")]
    [SetupLinkerArgument("--ignore-link-attributes", "false")]
    [SetupLinkerArgument("--used-attrs-only", "true")]
    [RemovedAssemblyReference("test", "optionalstub")]
    [Kept]
    public class ValueTypeMap
    {
        [Kept]
        public static void Main(string[] args)
        {
            UseTrimTargets();

            _ = new InstantiatedSource();
            _ = new InstantiatedConditionalSource();
            _ = new InstantiatedTrimmedConditionalSource();

            _ = TypeMapping.GetOrCreateExternalTypeMapping<RootHolder, int>();
            _ = TypeMapping.GetOrCreateProxyTypeMapping<RootHolder, int>();

            _ = InvalidTargetGeneric<int>();
            _ = InvalidValueGeneric<int>();
            _ = InvalidNestedGeneric<int>();
        }

        [Kept]
        [ExpectBodyModified]
        static void UseTrimTargets()
        {
            object? unknown = null;
            if (unknown is UsedTrimTargetA)
                unknown = 1;
            if (unknown is UsedTrimTargetB)
                unknown = 2;
        }

        [Kept]
        [ExpectedWarning("IL2124", "T")]
        static IReadOnlyDictionary<string, int> InvalidTargetGeneric<T>()
            => TypeMapping.GetOrCreateExternalTypeMapping<T, int>();

        [Kept]
        [ExpectedWarning("IL2124", "T")]
        static IReadOnlyDictionary<string, T> InvalidValueGeneric<T>()
            => TypeMapping.GetOrCreateExternalTypeMapping<RootHolder, T>();

        [Kept]
        [ExpectedWarning("IL2124", "OuterGeneric")]
        static IReadOnlyDictionary<Type, int> InvalidNestedGeneric<T>()
            => TypeMapping.GetOrCreateProxyTypeMapping<OuterGeneric<T>.InnerHolder, int>();

        [Kept(By = Tool.Trimmer)]
        class OuterGeneric<T>
        {
            [Kept(By = Tool.Trimmer)]
            public class InnerHolder;
        }

        [Kept(By = Tool.NativeAot)] // Kept by NativeAOT scanner, folded during codegen
        class UsedTrimTargetA;

        [Kept(By = Tool.NativeAot)] // Kept by NativeAOT scanner, folded during codegen
        class UsedTrimTargetB;

        class UnusedTrimTarget;

        [Kept]
        [KeptMember(".ctor()")]
        class InstantiatedSource;

        [Kept]
        [KeptMember(".ctor()")]
        class InstantiatedConditionalSource;

        [Kept]
        [KeptMember(".ctor()")]
        class InstantiatedTrimmedConditionalSource;

        class UninstantiatedSource;

        [Kept]
        [KeptAttributeAttribute(typeof(TypeMapTypeTargetAttribute), By = Tool.Trimmer)]
        [TypeMapTypeTargetAttribute(typeof(ForwardingHolder))]
        [TypeMapTypeTargetAttribute(typeof(AllTrimmedHolder))]
        [TypeMapTypeTargetAttribute("MissingHolder, MissingOptionalAssembly")]
        class RootHolder
        {
            [Kept]
            static int s_counter;

            [Kept]
            [KeptAttributeAttribute(typeof(TypeMapAttribute), By = Tool.Trimmer)]
            [TypeMapAttribute("preinit-const")]
            public static int GetPreinitConst() => 42;

            [Kept]
            [KeptAttributeAttribute(typeof(TypeMapAttribute), By = Tool.Trimmer)]
            [TypeMapAttribute("uncond")]
            public static int GetUnconditional() => ++s_counter;

            [Kept]
            [KeptAttributeAttribute(typeof(TypeMapAttribute), By = Tool.Trimmer)]
            [TypeMapAttribute("and-kept", typeof(UsedTrimTargetA), typeof(UsedTrimTargetB))]
            public static int GetAndKept() => ++s_counter;

            [TypeMapAttribute("and-trimmed", typeof(UsedTrimTargetA), typeof(UnusedTrimTarget))]
            public static int GetAndTrimmed() => ++s_counter;

            // Only the satisfied OR attribute is kept; the unsatisfied OR attribute is stripped even under --used-attrs-only.
            [Kept]
            [KeptAttributeAttribute(typeof(TypeMapAttribute), By = Tool.Trimmer)]
            [TypeMapAttribute("or-entry", typeof(UnusedTrimTarget))]
            [TypeMapAttribute("or-entry", typeof(UsedTrimTargetA))]
            public static int GetOrEntry() => ++s_counter;

            // Optional missing-assembly entries are skipped gracefully without failing compilation or keeping the method.
            [TypeMapAttribute("optional-trim-target", typeof(OptionalStubTrimTarget))]
            public static int GetOptionalTrimTarget() => ++s_counter;

            [TypeMapAssociationAttribute(typeof(OptionalStubSourceType))]
            [TypeMapAssociationAttribute(typeof(OptionalStubGeneric<int>))]
            public static int GetOptionalProxySource() => ++s_counter;

            [Kept]
            [KeptAttributeAttribute(typeof(TypeMapAssociationAttribute), By = Tool.Trimmer)]
            [TypeMapAssociationAttribute(typeof(InstantiatedSource))]
            public static int GetProxyInstantiated() => ++s_counter;

            [Kept]
            [KeptAttributeAttribute(typeof(TypeMapAssociationAttribute), By = Tool.Trimmer)]
            [TypeMapAssociationAttribute(typeof(InstantiatedConditionalSource), typeof(UsedTrimTargetA))]
            public static int GetProxyConditionalKept() => ++s_counter;

            [TypeMapAssociationAttribute(typeof(InstantiatedTrimmedConditionalSource), typeof(UnusedTrimTarget))]
            public static int GetProxyConditionalTrimmed() => ++s_counter;

            [TypeMapAssociationAttribute(typeof(UninstantiatedSource))]
            public static int GetProxyUninstantiated() => ++s_counter;

            // Wrong return type (string != int) on a marked holder must not have its unused [TypeMap] attribute kept under --used-attrs-only.
            [TypeMapAttribute("wrong-return-type")]
            public static string UnusedStringEntry() => "unused";
        }

        [Kept(By = Tool.Trimmer)]
        [KeptAttributeAttribute(typeof(TypeMapTypeTargetAttribute), By = Tool.Trimmer)]
        [TypeMapTypeTargetAttribute("Mono.Linker.Tests.Cases.Reflection.ValueTypeMap+LeafHolder")]
        class ForwardingHolder;

        [Kept]
        class LeafHolder
        {
            [Kept]
            static int s_leafCounter;

            [Kept]
            [KeptAttributeAttribute(typeof(TypeMapAttribute), By = Tool.Trimmer)]
            [TypeMapAttribute("from-leaf")]
            public static int GetFromLeaf() => ++s_leafCounter;
        }

        class AllTrimmedHolder
        {
            [TypeMapAttribute("dead", typeof(UnusedTrimTarget))]
            public static int DeadEntry() => 0;
        }
    }
}

// Polyfill for the new type map APIs until the bootstrap LKG SDK includes them.
namespace System.Runtime.InteropServices
{
    [Kept(By = Tool.Trimmer)]
    [KeptBaseType(typeof(Attribute), By = Tool.Trimmer)]
    [KeptAttributeAttribute(typeof(AttributeUsageAttribute), By = Tool.Trimmer)]
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class TypeMapAttribute : Attribute
    {
        [Kept(By = Tool.Trimmer)]
        public TypeMapAttribute(string value) { }

        [Kept(By = Tool.Trimmer)]
        [RequiresUnreferencedCode("Interop types may be removed by trimming")]
        public TypeMapAttribute(string value, params Type[] trimTargets) { }
    }

    [Kept(By = Tool.Trimmer)]
    [KeptBaseType(typeof(Attribute), By = Tool.Trimmer)]
    [KeptAttributeAttribute(typeof(AttributeUsageAttribute), By = Tool.Trimmer)]
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class TypeMapAssociationAttribute : Attribute
    {
        [Kept(By = Tool.Trimmer)]
        public TypeMapAssociationAttribute(Type source) { }

        [Kept(By = Tool.Trimmer)]
        [RequiresUnreferencedCode("Interop types may be removed by trimming")]
        public TypeMapAssociationAttribute(Type source, params Type[] trimTargets) { }
    }

    [Kept(By = Tool.Trimmer)]
    [KeptBaseType(typeof(Attribute), By = Tool.Trimmer)]
    [KeptAttributeAttribute(typeof(AttributeUsageAttribute), By = Tool.Trimmer)]
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public sealed class TypeMapTypeTargetAttribute : Attribute
    {
        [Kept(By = Tool.Trimmer)]
        public TypeMapTypeTargetAttribute(Type type) { }

        [Kept(By = Tool.Trimmer)]
        public TypeMapTypeTargetAttribute(string typeName) { }
    }

    [Kept(By = Tool.Trimmer)]
    public static class TypeMapping
    {
        [RequiresUnreferencedCode("Interop types may be removed by trimming")]
        public static IReadOnlyDictionary<string, Type> GetOrCreateExternalTypeMapping<TTypeMapGroup>()
            => throw new NotSupportedException();

        [Kept(By = Tool.Trimmer)]
        [RequiresUnreferencedCode("Interop types may be removed by trimming")]
        public static IReadOnlyDictionary<string, TValue> GetOrCreateExternalTypeMapping<TTypeMapTypeTarget, TValue>()
            => throw new NotSupportedException();

        [RequiresUnreferencedCode("Interop types may be removed by trimming")]
        public static IReadOnlyDictionary<Type, Type> GetOrCreateProxyTypeMapping<TTypeMapGroup>()
            => throw new NotSupportedException();

        [Kept(By = Tool.Trimmer)]
        [RequiresUnreferencedCode("Interop types may be removed by trimming")]
        public static IReadOnlyDictionary<Type, TValue> GetOrCreateProxyTypeMapping<TTypeMapTypeTarget, TValue>()
            => throw new NotSupportedException();
    }
}
