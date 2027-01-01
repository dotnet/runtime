// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Diagnostics.Tracing;
using System.Reflection;

using var source = new EventSource("DisabledEventSource");
using var listener = new Listener();
listener.EnableEvents(source, EventLevel.Informational);
listener.DisableEvents(source);

using var activities = new ActivitySource("Activities");
using var diagnostics = new DiagnosticListener("Diagnostics");
using var meter = new Meter("Metrics");

return IsTrimmed(typeof(object).Assembly, "System.Diagnostics.Tracing.EventPipeEventDispatcher") &
       IsTrimmed(typeof(ActivitySource).Assembly, "System.Diagnostics.DiagnosticSourceEventSource") &
       IsTrimmed(typeof(Meter).Assembly, "System.Diagnostics.Metrics.MetricsEventSource")
    ? 100
    : -1;

static bool IsTrimmed(Assembly assembly, string name)
{
    if (assembly.GetType(name, throwOnError: false) is null)
    {
        return true;
    }

    Console.Error.WriteLine($"{name} was not trimmed.");
    return false;
}

sealed class Listener : EventListener;
