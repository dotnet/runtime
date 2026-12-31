// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime;
using System.Runtime.CompilerServices;
using Xunit;

public class AsyncOSR
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long Sum(int count)
    {
        long sum = 0;
        for (int i = 0; i < count; i++)
        {
            sum += i;
        }
        return sum;
    }

    [Fact]
    public static void TestEntryPoint()
    {
        // Compile the method without reaching its patchpoint threshold.
        Sum(1);

        // There are no calls in the loop. An optional OSR compilation
        // should not increase the calling thread's JIT count.
        long before = JitInfo.GetCompiledMethodCount(currentThread: true);
        long result = Sum(1_000_000);
        long after = JitInfo.GetCompiledMethodCount(currentThread: true);

        Assert.Equal(499_999_500_000L, result);
        Assert.Equal(before, after);

        // The normal method entry must still accept a fresh frame.
        Assert.Equal(45L, Sum(10));
    }
}
