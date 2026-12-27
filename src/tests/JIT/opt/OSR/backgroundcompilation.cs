// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Tests that OSR methods are compiled in the background, and that a method that is called only once moves on to them.

using System;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Runtime.CompilerServices;
using System.Threading;

using Xunit;

public static class BackgroundCompilation
{
    private static volatile bool s_osrMethodLoadedInBackground;
    private static long s_loopThreadId;

    [Fact]
    public static void OSRMethodIsCompiledInBackground()
    {
        using var listener = new OSRMethodListener();
        int[] values = new int[1000];
        for (int i = 0; i < values.Length; i++)
            values[i] = i;

        // Use a new thread. If a thread still waits for an OSR method that it requested earlier, it may compile the next one itself.
        long sum = 0;
        int passes = 0;
        var thread = new Thread(() => sum = Loop(values, out passes));
        thread.Start();
        thread.Join();

        Assert.NotEqual(0, s_loopThreadId);
        Assert.True(s_osrMethodLoadedInBackground, "No OSR method was compiled in the background");
        Assert.Equal(passes * 499500L, sum);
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

            if (s_osrMethodLoadedInBackground)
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
                // The thread that runs the loop loads its tier 0 code first
                if (s_loopThreadId == 0)
                    s_loopThreadId = data.OSThreadId;
            }
            else if (data.OSThreadId != s_loopThreadId)
            {
                s_osrMethodLoadedInBackground = true;
            }
        }
    }
}
