// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class GenericDelegateModuleInitializer
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CallMethod<T>() where T : class => ((Action)GenericMethodLibrary.Target<T>)();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CallOwner<T>() where T : class => ((Action)GenericOwnerLibrary<T>.Target)();

    [Fact]
    public static void GenericMethod()
    {
        CallMethod<object>();
        Assert.True(AppContext.TryGetSwitch("GenericMethodLibrary.Initialized", out bool initialized) && initialized);
    }

    [Fact]
    public static void GenericOwner()
    {
        CallOwner<object>();
        Assert.True(AppContext.TryGetSwitch("GenericOwnerLibrary.Initialized", out bool initialized) && initialized);
    }
}
