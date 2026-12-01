// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class InlineInterfaceClassInit
{
    private static bool s_initialized;

    private interface I
    {
        static I() => s_initialized = true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        sealed int Get() => 42;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Invoke(I receiver) => receiver.Get();

    [Fact]
    public static void TestEntryPoint()
    {
        Assert.Throws<NullReferenceException>(() => Invoke(null));
        Assert.False(s_initialized);
    }
}
