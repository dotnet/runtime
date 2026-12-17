// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;

namespace System.Runtime.InteropServices
{
    /// <summary>
    /// Specifies an association between a source type and the value returned by the attributed method.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class TypeMapAssociationAttribute : Attribute
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TypeMapAssociationAttribute"/> class.
        /// </summary>
        /// <param name="source">The source type for the association.</param>
        /// <remarks>
        /// This mapping will only exist in the type map if trimming observes
        /// an allocation using the <see cref="System.Type"/> represented by <paramref name="source"/>.
        /// </remarks>
        public TypeMapAssociationAttribute(Type source) { }

        /// <summary>
        /// Initializes a new instance of the <see cref="TypeMapAssociationAttribute"/> class.
        /// </summary>
        /// <param name="source">The source type for the association.</param>
        /// <param name="trimTargets">The additional types used by the trimmer to determine type map inclusion.</param>
        /// <remarks>
        /// This mapping will only exist in the type map if trimming observes
        /// an allocation using the <see cref="System.Type"/> represented by <paramref name="source"/>
        /// and type checks for all of the types in <paramref name="trimTargets"/>.
        /// </remarks>
        [RequiresUnreferencedCode("Interop types may be removed by trimming")]
        public TypeMapAssociationAttribute(Type source, params Type[] trimTargets) { }
    }

    /// <summary>
    /// Create a type association between a type and its proxy.
    /// </summary>
    /// <typeparam name="TTypeMapGroup">Type map group</typeparam>
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    public sealed class TypeMapAssociationAttribute<TTypeMapGroup> : Attribute
    {
        /// <summary>
        /// Create an association between two types in the type map.
        /// </summary>
        /// <param name="source">Target type.</param>
        /// <param name="proxy">Type to associated with <paramref name="source"/>.</param>
        /// <remarks>
        /// This mapping will only exist in the type map if trimming observes
        /// an allocation using the <see cref="System.Type"/> represented by <paramref name="source"/>.
        /// </remarks>
        public TypeMapAssociationAttribute(Type source, Type proxy) { }
    }
}
