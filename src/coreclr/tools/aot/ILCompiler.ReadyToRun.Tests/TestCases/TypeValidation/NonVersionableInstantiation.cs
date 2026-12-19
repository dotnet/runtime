// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using NonVersionableInstantiationDependency;

namespace TypeValidation;

public static class NonVersionableInstantiation
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int ExternalInstantiationSize() => Unsafe.SizeOf<ExternalStruct?>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int PrimitiveInstantiationSize() => Unsafe.SizeOf<int?>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int ExternalInstantiationValue(ExternalGeneric<ExternalStruct> value) => value.GetValue().Value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int PrimitiveInstantiationValue(ExternalGeneric<int> value) => value.GetValue();
}
