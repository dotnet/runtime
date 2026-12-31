// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Threading;
using TestLibrary;
using Xunit;

public class AsyncOSR
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long Sum(int count, bool observe, out bool transitioned)
    {
        long sum = 0;
        (int, int) initialOffsets = default;
        transitioned = false;
        for (int i = 0; i < count; i++)
        {
            sum += i;
            if (observe && !transitioned && (i & 1023) == 0)
            {
                // Compare two sites in the same activation in case a single
                // native offset coincides across tiers. Ordinary tier promotion
                // cannot change the code executing in an existing frame.
                int a = new StackFrame().GetNativeOffset();
                int b = new StackFrame().GetNativeOffset();
                Assert.True(a != StackFrame.OFFSET_UNKNOWN && b != StackFrame.OFFSET_UNKNOWN,
                            "Native offsets are unavailable.");
                if (i == 0)
                {
                    initialOffsets = (a, b);
                }
                else if ((a, b) != initialOffsets)
                {
                    transitioned = true;
                }
                else
                {
                    Thread.Sleep(1);
                }
            }
        }
        return sum;
    }

    [SkipOnCoreClr("Stress modes can suppress OSR.", RuntimeTestModes.AnyJitStress)]
    [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsCoreCLR), nameof(PlatformDetection.Is64BitProcess))]
    public static void TestEntryPoint()
    {
        // Compile the method without reaching its patchpoint threshold.
        Sum(1, false, out _);

        // Keep stack walking out of this measurement. It can itself trigger JIT.
        long before = JitInfo.GetCompiledMethodCount(currentThread: true);
        long result = Sum(1_000_000, false, out _);
        long after = JitInfo.GetCompiledMethodCount(currentThread: true);

        Assert.Equal(499_999_500_000L, result);
        Assert.Equal(before, after);

        // A dropped request also leaves the foreground JIT count unchanged.
        // Revisit the same patchpoint and require an actual transition.
        Assert.Equal(499_999_500_000L, Sum(1_000_000, true, out bool transitioned));
        Assert.True(transitioned, "No OSR transition observed in the running loop.");
        Assert.Equal(45L, Sum(10, false, out _));
    }
}
