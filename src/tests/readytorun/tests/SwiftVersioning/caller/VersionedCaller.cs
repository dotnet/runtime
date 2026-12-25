// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

public static unsafe class VersionedCaller
{
    // Reading fields here could trigger a field-offset check unrelated to Swift lowering.
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Call(delegate* unmanaged[Swift]<VersionedValue, int> callback, VersionedValue value)
        => callback(value);
}
