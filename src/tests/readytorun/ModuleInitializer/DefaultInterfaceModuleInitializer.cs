// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using Xunit;

public class DefaultInterfaceModuleInitializer
{
    private sealed class Receiver<T> : IDefaultInterface<T> { }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Call<T>(IDefaultInterface<T> receiver) where T : class => receiver.IsInitialized();

    [Fact]
    public static void TestEntryPoint()
    {
        Assert.True(Call<object>(new Receiver<object>()));
    }
}
