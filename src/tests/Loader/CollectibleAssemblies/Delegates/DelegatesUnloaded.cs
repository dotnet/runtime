// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;

public sealed class CollectibleType : IHasName
{
    public static string Name() => "CollectibleType.Name";
}

public static class ExactFactories
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Func<string> ClosedGenericInstanceMethodExact() => new InstanceUtil().Name<CollectibleType>;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Func<string> ClosedGenericVirtualMethodExact() => new InstanceUtil().VirtualName<CollectibleType>;
}
