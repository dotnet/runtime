// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics.Metrics;
using System.Diagnostics.Tracing;

namespace BlazorBasicTestApp;

internal static class ManagedListenerProbe
{
    public static void Run()
    {
        using (var listener = new TestListener())
        using (var source = new TestEventSource())
        {
            listener.EnableEvents(source, EventLevel.Informational);
            Guid activityId = Guid.Parse("47cb5016-3247-4e16-a3c8-40852ab54809");
            EventSource.SetCurrentThreadActivityId(activityId, out Guid previousActivityId);
            try
            {
                source.Message(42);
            }
            finally
            {
                EventSource.SetCurrentThreadActivityId(previousActivityId);
            }
            listener.DisableEvents(source);
            Console.WriteLine($"Managed listener received: {listener.Received}");
            Console.WriteLine($"Managed listener received event: {listener.Received == 42}");
            Console.WriteLine($"Managed listener preserved activity ID: {listener.ActivityId == activityId}");
        }

        using (var listener = new TestListener())
        using (var source = new EventSource("BrowserTestDynamic"))
        {
            listener.EnableEvents(source, EventLevel.Informational);
            source.Write("Message", new EventSourceOptions { Level = EventLevel.Informational });
            Console.WriteLine($"Managed listener received dynamic event: {listener.ReceivedDynamic}");
        }
    }

    public static void RunMetrics()
    {
        using var meter = new Meter("BrowserTestMetrics");
        using var listener = new MeterListener();
        int measurement = 0;
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (ReferenceEquals(instrument.Meter, meter))
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<int>((_, value, _, _) => measurement += value);
        listener.Start();
        meter.CreateCounter<int>("measurements").Add(7);
        Console.WriteLine($"Managed listener received measurement: {measurement}");
    }

    private sealed class TestEventSource : EventSource
    {
        [Event(1)]
        public void Message(int value) => WriteEvent(1, value);
    }

    private sealed class TestListener : EventListener
    {
        public int? Received { get; private set; }
        public Guid ActivityId { get; private set; }
        public bool ReceivedDynamic { get; private set; }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (eventData.EventId == 1 && eventData.EventSource is TestEventSource)
            {
                Received = (int)eventData.Payload![0]!;
                ActivityId = eventData.ActivityId;
            }
            if (eventData.EventSource.Name == "BrowserTestDynamic" && eventData.EventName == "Message")
                ReceivedDynamic = true;
        }
    }
}
