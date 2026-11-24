// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class DeferredMethodEntryLookup
{
    private static Type Target<T>() => typeof(T);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<Type> Bind<T>() => new Func<Type>(Target<T>);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe delegate* managed<Type> Pointer<T>() => &Target<T>;

    private readonly unsafe struct Holder
    {
        public readonly delegate* managed<Type> Pointer;
        public Holder(delegate* managed<Type> pointer) => Pointer = pointer;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe Holder Wrap<T>() => new Holder(&Target<T>);

    [OuterLoop]
    [Fact]
    public static unsafe void TestEntryPoint()
    {
        Assert.Equal(typeof(string), Bind<string>()());
        Assert.Equal(typeof(object), Bind<object>()());
        Assert.Equal(typeof(string), Pointer<string>()());
        Assert.Equal(typeof(object), Wrap<object>().Pointer());
    }
}
