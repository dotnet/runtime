// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics.Metrics;
using System.Reflection;

using var meter = new Meter("DisabledMetrics");
using var listener = new MeterListener();
listener.Start();
meter.CreateCounter<int>("counter").Add(1);
meter.CreateObservableCounter("observable", static () => 1);
listener.RecordObservableInstruments();

if (HasCallback("System.Diagnostics.Metrics.MeterListener", "NotifyMeasurement"))
{
    Console.Error.WriteLine("MeterListener.NotifyMeasurement was not trimmed.");
    return -1;
}

return 100;

static bool HasCallback(string typeName, string methodName) =>
    typeof(Meter).Assembly.GetType(typeName, throwOnError: false)
        ?.GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic) is not null;
