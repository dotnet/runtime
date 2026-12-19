// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace Mono.Linker.Tests.Cases.Reflection.Dependencies
{
#if !STANDALONE_NONLIBRARY_CALLER
    public class OptionalStubSourceType;
    public class OptionalStubTrimTarget;
    public class OptionalStubGeneric<T>;
#endif

#if !OPTIONAL_STUB_ONLY
#pragma warning disable IL2026
    public static class NonLibraryValueMapCaller
    {
        public static IReadOnlyDictionary<string, object> GetExternal()
            => TypeMapping.GetOrCreateExternalTypeMapping<NonLibraryHolder, object>();
    }

    public sealed class NonLibraryHolder
    {
        [TypeMap("kept-uncond")]
        public static object CreateUnconditional() => new object();

        [TypeMap("pruned-cond", typeof(UnusedNonLibraryCondition))]
        public static object CreatePrunedConditional() => new object();
    }

    public sealed class UnusedNonLibraryCondition;
#pragma warning restore IL2026
#endif
}

#if STANDALONE_NONLIBRARY_CALLER
namespace System.Runtime.InteropServices
{
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    internal sealed class TypeMapAttribute : Attribute
    {
        public TypeMapAttribute(string value) { }

        [RequiresUnreferencedCode("Interop types may be removed by trimming")]
        public TypeMapAttribute(string value, params Type[] trimTargets) { }
    }

    internal static class TypeMapping
    {
        [RequiresUnreferencedCode("Interop types may be removed by trimming")]
        public static IReadOnlyDictionary<string, TValue> GetOrCreateExternalTypeMapping<TTypeMapTypeTarget, TValue>()
            => throw new NotSupportedException();
    }
}
#endif
