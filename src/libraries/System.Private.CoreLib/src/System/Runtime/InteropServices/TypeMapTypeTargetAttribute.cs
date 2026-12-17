// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace System.Runtime.InteropServices;

/// <summary>
/// Specifies an additional type whose attributed methods should be inspected during type map building.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class TypeMapTypeTargetAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TypeMapTypeTargetAttribute"/> class.
    /// </summary>
    /// <param name="type">The target type containing type map entry methods or further type targets.</param>
    public TypeMapTypeTargetAttribute(Type type) { }

    /// <summary>
    /// Initializes a new instance of the <see cref="TypeMapTypeTargetAttribute"/> class.
    /// </summary>
    /// <param name="typeName">The name of the target type containing type map entry methods or further type targets.</param>
    public TypeMapTypeTargetAttribute(string typeName) { }
}
