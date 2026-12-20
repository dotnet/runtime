// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

namespace Runtime_139649;

public class Runtime_139649
{
    public class Holder<T>
    {
        public int Value;
    }

    public static class G<T>
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int Test(Holder<T> a, Holder<string> b)
        {
            int x = a.Value;
            b.Value = 2;
            int y = a.Value;
            return x * 10 + y;
        }
    }

    [Fact]
    public static void TestEntryPoint()
    {
        Holder<string> h = new Holder<string> { Value = 1 };
        Assert.Equal(12, G<string>.Test(h, h));
    }
}
