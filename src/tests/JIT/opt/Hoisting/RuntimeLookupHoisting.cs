// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Xunit;

public class RuntimeLookupHoisting
{
    [Fact]
    public static void TestEntryPoint()
    {
        Assert.Equal(3, new Shared<string>().TwoLookups(3));
        Assert.Equal(0, new Shared<object>().TwoLookups(0));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static int Consume(Type first, Type second) => first != second ? 1 : 0;

    private class Shared<T>
    {
        // Both lookups load their context from "this". The loop must not run either of them again.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public int TwoLookups(int n)
        {
            // ARM64: cbz {{x[0-9]+}}
            // ARM64: cbz {{x[0-9]+}}
            // ARM64: [[LOOP:G_M[0-9]+_IG[0-9]+]]:
            // ARM64-NOT: cbz {{x[0-9]+}}
            // ARM64: RuntimeLookupHoisting:Consume
            // ARM64: cbnz {{w[0-9]+}}, [[LOOP]]
            int sum = 0;
            for (int i = 0; i < n; i++)
            {
                sum += Consume(typeof(List<T>), typeof(HashSet<T>));
            }

            return sum;
        }
    }
}
