// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public static class Runtime_140048
{
    private class MyException<T> : Exception { }

    private static bool IsEnabled => false;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run<T>()
    {
        // The JIT only finds out that this is unreachable when it inlines IsEnabled.
        if (IsEnabled)
        {
            try
            {
                Console.WriteLine();
            }
            catch (MyException<T>)
            {
                Console.WriteLine();
            }
        }
    }

    [Fact]
    public static void TestEntryPoint() => Run<string>();
}
