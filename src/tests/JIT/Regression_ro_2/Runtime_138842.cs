// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Runtime_138842;

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using Xunit;

public class Runtime_138842
{
    private interface IFoo
    {
        int M();
    }

    private sealed class Foo : IFoo
    {
        public int M() => 1;
    }

    [Fact]
    public static void TestEntryPoint()
    {
        IFoo f = new Foo();
        int x = 42;
        for (int i = 0; i < 200; i++)
        {
            Assert.Equal(typeof(int), Test(f, __makeref(x)));
            Thread.Sleep(1);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type Test(IFoo f, TypedReference tr)
    {
        f.M();
        return __reftype(tr);
    }
}
