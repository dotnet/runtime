// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

namespace Runtime_133861;

public class Runtime_133861
{
    private sealed class C
    {
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public int Test(C o, int n, int acc)
        {
            if (n == 0)
            {
                return acc;
            }

            return o.Test(o, n - 1, acc + n);
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public int TestChanging(C o, C next, int n, int acc)
        {
            if (n == 0)
            {
                return acc;
            }

            return o.TestChanging(next, null, n - 1, acc + n);
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public int TestArrayReceiver(C[] arr, int n, int acc)
        {
            if (n == 0)
            {
                return acc;
            }

            return arr[n - 1].TestArrayReceiver(arr, n - 1, acc + n);
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public int TestArgThrowsFirst(C o, int n, int div)
        {
            if (n == 0)
            {
                return 0;
            }

            return o.TestArgThrowsFirst(o, n - 1, n / div);
        }
    }

    [Fact]
    public static void TestEntryPoint()
    {
        C c = new C();

        Assert.Equal(15, c.Test(c, 5, 0));
        Assert.Equal(42, c.Test(null, 0, 42));
        Assert.Throws<NullReferenceException>(() => c.Test(null, 1, 0));
        Assert.Throws<NullReferenceException>(() => c.Test(null, 5, 0));

        Assert.Equal(3, c.TestChanging(c, c, 2, 0));
        Assert.Equal(1, c.TestChanging(c, null, 1, 0));
        Assert.Throws<NullReferenceException>(() => c.TestChanging(c, null, 2, 0));

        Assert.Equal(3, c.TestArrayReceiver(new C[] { c, c }, 2, 0));
        Assert.Throws<NullReferenceException>(() => c.TestArrayReceiver(new C[] { null, c }, 2, 0));

        Assert.Throws<DivideByZeroException>(() => c.TestArgThrowsFirst(null, 1, 0));
    }
}
