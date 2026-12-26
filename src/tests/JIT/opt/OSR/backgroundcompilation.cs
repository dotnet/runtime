// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Tests that OSR methods are compiled in the background, and that a method that is called only once moves on to them.

using System;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Runtime.CompilerServices;

using Xunit;

public static class BackgroundCompilation
{
    private static volatile bool s_osrMethodLoaded;
    private static long s_osrMethodLoadThreadId;

    [Fact]
    public static void OSRMethodIsCompiledInBackground()
    {
        using var listener = new OSRMethodListener();
        int[] values = new int[1000];
        for (int i = 0; i < values.Length; i++)
            values[i] = i;

        long sum = Loop(values, out int passes);

        Assert.True(s_osrMethodLoaded, "The OSR method was not created");
        Assert.Equal(passes * 499500L, sum);
        Assert.NotEqual(listener.LoopThreadId, s_osrMethodLoadThreadId);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long Loop(int[] values, out int passes)
    {
        long sum = 0;
        long startTimestamp = Stopwatch.GetTimestamp();
        int passesAfterLoad = 0;

        // Continue for a while after the OSR method is loaded so that it also runs
        for (passes = 0; passesAfterLoad < 1000; passes++)
        {
            for (int i = 0; i < values.Length; i++)
                sum += values[i];

            if (s_osrMethodLoaded)
                passesAfterLoad++;
            else if (Stopwatch.GetElapsedTime(startTimestamp).TotalMinutes > 5) // Long enough for GC stress
                break;
        }

        return sum;
    }

    private sealed class OSRMethodListener : EventListener
    {
        private const EventKeywords JitKeyword = (EventKeywords)0x10;
        private const uint OptimizedTier1OSR = 5;

        // The thread that runs the loop also loads the tier 0 code of the loop
        public long LoopThreadId { get; private set; }

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "Microsoft-Windows-DotNETRuntime")
                EnableEvents(source, EventLevel.Verbose, JitKeyword);
        }

        protected override void OnEventWritten(EventWrittenEventArgs data)
        {
            if (data.EventName?.StartsWith("MethodLoadVerbose") != true ||
                (string)data.Payload[data.PayloadNames.IndexOf("MethodName")] != nameof(Loop))
            {
                return;
            }

            uint flags = (uint)data.Payload[data.PayloadNames.IndexOf("MethodFlags")];
            if (((flags >> 7) & 7) != OptimizedTier1OSR)
            {
                LoopThreadId = data.OSThreadId;
                return;
            }

            s_osrMethodLoadThreadId = data.OSThreadId;
            s_osrMethodLoaded = true;
        }
    }
}
