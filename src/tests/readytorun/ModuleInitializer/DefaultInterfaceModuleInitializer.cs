// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class DefaultInterfaceModuleInitializer
{
    private sealed class Receiver<T> : IDefaultInterface<T> { }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Call<T>(IDefaultInterface<T> receiver) where T : class => receiver.Invoke();

    [Fact]
    public static void TestEntryPoint()
    {
        Call<object>(new Receiver<object>());
        Assert.True(AppContext.TryGetSwitch("DefaultInterfaceLibrary.Initialized", out bool initialized) && initialized);
    }
}
