// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Mono.Linker.Tests.Cases.Expectations.Assertions;
using Mono.Linker.Tests.Cases.Expectations.Metadata;
using Mono.Linker.Tests.Cases.Reflection.Dependencies;

namespace Mono.Linker.Tests.Cases.Libraries
{
    [IgnoreTestCase("NativeAOT doesn't implement library trimming the same way", IgnoredBy = Tool.NativeAot)]
    [KeptAttributeAttribute(typeof(IgnoreTestCaseAttribute), By = Tool.Trimmer)]
    [Define("STANDALONE_LIBRARY_TYPEMAP_TEST")]
    [SetupCompileBefore("optionalstub.dll", new[] { "../Reflection/Dependencies/ValueTypeMapOptionalStub.cs" }, removeFromLinkerInput: true)]
    [SetupLinkerArgument("-a", "test", "library")]
    [SetupLinkerArgument("--ignore-link-attributes", "true")]
    [RemovedAssemblyReference("test", "optionalstub")]
    [Kept]
    public class LibraryModeValueTypeMap
    {
        [Kept]
        public LibraryModeValueTypeMap()
        {
        }

        [Kept]
        public static void Main()
        {
        }

        [Kept]
        public static IReadOnlyDictionary<string, object> GetExternal()
            => TypeMapping.GetOrCreateExternalTypeMapping<InternalRootHolder, object>();

        [Kept]
        public static IReadOnlyDictionary<Type, object> GetProxy()
            => TypeMapping.GetOrCreateProxyTypeMapping<InternalRootHolder, object>();

        [Kept]
        [KeptAttributeAttribute(typeof(TypeMapTypeTargetAttribute))]
        [TypeMapTypeTargetAttribute(typeof(InternalSecondaryHolder))]
        internal sealed class InternalRootHolder
        {
            [Kept]
            [KeptAttributeAttribute(typeof(TypeMapAttribute))]
            [TypeMapAttribute("conditional-ext", typeof(UninstantiatedInternalCondition))]
            internal static object CreateConditional() => new object();

            [Kept]
            [KeptAttributeAttribute(typeof(TypeMapAssociationAttribute))]
            [TypeMapAssociationAttribute(typeof(OptionalStubSourceType))]
            internal static object CreateOptionalSource() => new object();

            [Kept]
            [KeptAttributeAttribute(typeof(TypeMapAssociationAttribute))]
            [TypeMapAssociationAttribute(typeof(OptionalStubGeneric<>))]
            internal static object CreateOptionalOpenGenericSource() => new object();

            internal static object UnattributedDeadHelper() => new object();
        }

        [Kept]
        internal sealed class InternalSecondaryHolder
        {
            [Kept]
            [KeptAttributeAttribute(typeof(TypeMapAttribute))]
            [TypeMapAttribute("secondary-optional-trim", typeof(OptionalStubTrimTarget))]
            internal static object CreateSecondary() => new object();
        }

        internal sealed class UninstantiatedInternalCondition;
    }
}

#if STANDALONE_LIBRARY_TYPEMAP_TEST
namespace System.Runtime.InteropServices
{
    [Kept]
    [KeptBaseType(typeof(Attribute))]
    [KeptAttributeAttribute(typeof(AttributeUsageAttribute))]
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class TypeMapAttribute : Attribute
    {
        [Kept]
        public TypeMapAttribute(string value) { }

        [Kept]
        [KeptAttributeAttribute(typeof(RequiresUnreferencedCodeAttribute))]
        [RequiresUnreferencedCode("Interop types may be removed by trimming")]
        public TypeMapAttribute(string value, [KeptAttributeAttribute(typeof(ParamArrayAttribute))] params Type[] trimTargets) { }
    }

    [Kept]
    [KeptBaseType(typeof(Attribute))]
    [KeptAttributeAttribute(typeof(AttributeUsageAttribute))]
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class TypeMapAssociationAttribute : Attribute
    {
        [Kept]
        public TypeMapAssociationAttribute(Type source) { }

        [Kept]
        [KeptAttributeAttribute(typeof(RequiresUnreferencedCodeAttribute))]
        [RequiresUnreferencedCode("Interop types may be removed by trimming")]
        public TypeMapAssociationAttribute(Type source, [KeptAttributeAttribute(typeof(ParamArrayAttribute))] params Type[] trimTargets) { }
    }

    [Kept]
    [KeptBaseType(typeof(Attribute))]
    [KeptAttributeAttribute(typeof(AttributeUsageAttribute))]
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public sealed class TypeMapTypeTargetAttribute : Attribute
    {
        [Kept]
        public TypeMapTypeTargetAttribute(Type type) { }

        [Kept]
        public TypeMapTypeTargetAttribute(string typeName) { }
    }

    [Kept]
    public static class TypeMapping
    {
        [Kept]
        [KeptAttributeAttribute(typeof(RequiresUnreferencedCodeAttribute))]
        [RequiresUnreferencedCode("Interop types may be removed by trimming")]
        public static IReadOnlyDictionary<string, TValue> GetOrCreateExternalTypeMapping<TTypeMapTypeTarget, TValue>()
            => throw new NotSupportedException();

        [Kept]
        [KeptAttributeAttribute(typeof(RequiresUnreferencedCodeAttribute))]
        [RequiresUnreferencedCode("Interop types may be removed by trimming")]
        public static IReadOnlyDictionary<Type, TValue> GetOrCreateProxyTypeMapping<TTypeMapTypeTarget, TValue>()
            => throw new NotSupportedException();
    }
}
#endif
