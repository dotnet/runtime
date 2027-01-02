// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;

namespace System.Runtime.Versioning
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Method, Inherited = false)]
    internal sealed class NonVersionableAttribute : Attribute
    {
    }
}

namespace NonVersionableInstantiationDependency
{
    public struct ExternalStruct
    {
        public int Value;
    }

    [System.Runtime.Versioning.NonVersionable]
    public struct ExternalGeneric<T> where T : struct
    {
        public T Value;

        [System.Runtime.Versioning.NonVersionable]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public T GetValue() => Value;
    }
}
