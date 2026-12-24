// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Tests that methods are promoted to tier 1 while other methods keep being called for the first time, at a rate that is low but
// high enough for a new method to be called in every period of the tiering delay.

using System;
using System.Diagnostics.Tracing;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;

using Xunit;

public static class SteadyNewMethods
{
    [Fact]
    public static void HotMethodIsPromoted()
    {
        using var listener = new HotMethodListener();
        MethodInfo newMethod = typeof(SteadyNewMethods).GetMethod(nameof(NewMethod), BindingFlags.NonPublic | BindingFlags.Static);
        Type[] types =
        {
            typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong),
            typeof(float), typeof(double), typeof(char), typeof(bool), typeof(decimal), typeof(Guid), typeof(DateTime), typeof(TimeSpan)
        };

        int sum = 0, expectedSum = 0;
        for (int i = 0; !listener.ReachedTier1.IsSet; i++)
        {
            // Promotion is expected after about one to two seconds. The number of new methods is enough for at least 40 seconds.
            Assert.True(
                i < types.Length * types.Length * types.Length,
                "The hot method was not promoted to tier 1 while new methods were being called");

            // Separate code is generated for each instantiation over value types
            Type[] arguments = { types[i % types.Length], types[i / types.Length % types.Length], types[i / types.Length / types.Length] };
            newMethod.MakeGenericMethod(arguments).CreateDelegate<Action>()();

            for (int j = 0; j < 100; j++)
            {
                sum += HotMethod(j);
                expectedSum += j ^ 0x55;
            }

            Thread.Sleep(10);
        }

        Assert.Equal(expectedSum, sum);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int HotMethod(int x) => x ^ 0x55;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void NewMethod<T, U, V>()
    {
    }

    private sealed class HotMethodListener : EventListener
    {
        private const EventKeywords JitKeyword = (EventKeywords)0x10;
        private const uint OptimizedTier1 = 4;

        public readonly ManualResetEventSlim ReachedTier1 = new ManualResetEventSlim();

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "Microsoft-Windows-DotNETRuntime")
                EnableEvents(source, EventLevel.Verbose, JitKeyword);
        }

        protected override void OnEventWritten(EventWrittenEventArgs data)
        {
            // The event source may be enabled before the fields of this class are initialized
            if (data.EventName?.StartsWith("MethodLoadVerbose") != true || ReachedTier1 is null)
                return;

            uint flags = (uint)data.Payload[data.PayloadNames.IndexOf("MethodFlags")];
            if ((string)data.Payload[data.PayloadNames.IndexOf("MethodName")] == nameof(HotMethod) &&
                ((flags >> 7) & 7) == OptimizedTier1)
            {
                ReachedTier1.Set();
            }
        }
    }
}
