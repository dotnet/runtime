// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace System.Runtime.InteropServices
{
    /// <summary>
    /// Entry type for interop type mapping logic.
    /// </summary>
    public static partial class TypeMapping
    {
        /// <summary>
        /// Returns the External type type map generated for the current application.
        /// </summary>
        /// <typeparam name="TTypeMapGroup">Type map group</typeparam>
        /// <returns>Requested type map</returns>
        /// <remarks>
        /// Call sites are treated as an intrinsic by the Trimmer and implemented inline.
        /// </remarks>
        [RequiresUnreferencedCode("Interop types may be removed by trimming")]
        public static IReadOnlyDictionary<string, Type> GetOrCreateExternalTypeMapping<TTypeMapGroup>()
        {
            return TypeMapLazyDictionary.CreateExternalTypeMap((RuntimeType)typeof(TTypeMapGroup));
        }

        /// <summary>
        /// Returns the external type map generated for the specified root target type and value type.
        /// </summary>
        /// <typeparam name="TTypeMapTypeTarget">The root type to inspect for type map entries and target attributes.</typeparam>
        /// <typeparam name="TValue">The value type produced by the type map entries.</typeparam>
        /// <returns>The requested external type map.</returns>
        /// <remarks>
        /// Call sites are treated as an intrinsic by the Trimmer and implemented inline.
        /// </remarks>
        [RequiresUnreferencedCode("Interop types may be removed by trimming")]
        public static IReadOnlyDictionary<string, TValue> GetOrCreateExternalTypeMapping<TTypeMapTypeTarget, TValue>()
        {
            return TypeMapLazyDictionary.CreateExternalTypeMap<TTypeMapTypeTarget, TValue>();
        }

        /// <summary>
        /// Returns the associated type type map generated for the current application.
        /// </summary>
        /// <typeparam name="TTypeMapGroup">Type map group</typeparam>
        /// <returns>Requested type map</returns>
        /// <remarks>
        /// Call sites are treated as an intrinsic by the Trimmer and implemented inline.
        /// </remarks>
        [RequiresUnreferencedCode("Interop types may be removed by trimming")]
        public static IReadOnlyDictionary<Type, Type> GetOrCreateProxyTypeMapping<TTypeMapGroup>()
        {
            return TypeMapLazyDictionary.CreateProxyTypeMap((RuntimeType)typeof(TTypeMapGroup));
        }

        /// <summary>
        /// Returns the associated proxy type map generated for the specified root target type and value type.
        /// </summary>
        /// <typeparam name="TTypeMapTypeTarget">The root type to inspect for type map entries and target attributes.</typeparam>
        /// <typeparam name="TValue">The value type produced by the type map entries.</typeparam>
        /// <returns>The requested proxy type map.</returns>
        /// <remarks>
        /// Call sites are treated as an intrinsic by the Trimmer and implemented inline.
        /// </remarks>
        [RequiresUnreferencedCode("Interop types may be removed by trimming")]
        public static IReadOnlyDictionary<Type, TValue> GetOrCreateProxyTypeMapping<TTypeMapTypeTarget, TValue>()
        {
            return TypeMapLazyDictionary.CreateProxyTypeMap<TTypeMapTypeTarget, TValue>();
        }
    }
}
